using System.Text;
using System.Text.RegularExpressions;

namespace BaixaNotas;

/// <summary>
/// Quais notas já estão na pasta de destino, identificadas pela chave de acesso:
/// pelo nome do arquivo (ex.: "3526...7829.xml", "NFe3526...-nfe.pdf", como o consultadanfe salva),
/// pelos arquivos que o próprio programa gravou, ou lendo o XML.
///
/// Para poupar o computador (e o Google Drive), as pastas de ano (2024, 2025...) não são varridas inteiras:
/// cada pasta de mês só é lida quando chega uma nota daquele mês (o mês vem dentro da chave de acesso),
/// junto com o mês anterior e o seguinte. O resto da pasta (arquivos soltos, outras subpastas) é lido uma vez.
/// </summary>
public class IndicePasta
{
    public record Arquivos(string? Xml, string? Pdf)
    {
        public bool Completa => Xml != null && Pdf != null;
    }

    private readonly Dictionary<string, Arquivos> _notas = new();
    private readonly HashSet<string> _mesesLidos = new();
    private string _raiz = "";
    private Estado _estado = new();
    private readonly Dictionary<string, string> _nossos = new(StringComparer.OrdinalIgnoreCase);

    public int Total => _notas.Count;
    public int Completas => _notas.Values.Count(a => a.Completa);

    public IEnumerable<(string Chave, Arquivos Arquivos)> Todas() => _notas.Select(kv => (kv.Key, kv.Value)).ToList();

    public Arquivos? Obter(string chave)
    {
        if (chave.Length == 44 && int.TryParse(chave.AsSpan(2, 2), out var aa) && int.TryParse(chave.AsSpan(4, 2), out var mm) && mm is >= 1 and <= 12)
        {
            var mes = new DateTimeOffset(2000 + aa, mm, 1, 12, 0, 0, TimeSpan.Zero);
            for (int d = -1; d <= 1; d++) CarregarMes(mes.AddMonths(d));
        }
        return _notas.GetValueOrDefault(chave);
    }

    public bool Completa(string chave) => Obter(chave)?.Completa == true;

    public void Registrar(string chave, string? xml = null, string? pdf = null)
    {
        var atual = _notas.GetValueOrDefault(chave);
        _notas[chave] = new Arquivos(xml ?? atual?.Xml, pdf ?? atual?.Pdf);
    }

    private static readonly Regex ChaveNoNome = new(@"(?<!\d)\d{44}(?!\d)", RegexOptions.Compiled);
    private static readonly Regex ChaveNoXml = new(@"Id=""NFe(\d{44})""", RegexOptions.Compiled);
    private static readonly Regex PastaDeAno = new(@"^\d{4}(\D|$)", RegexOptions.Compiled);

    /// <param name="hoje">Se informado, já lê os meses recentes (este e os dois anteriores).</param>
    public static IndicePasta Construir(string pasta, Estado estado, DateTimeOffset? hoje = null)
    {
        var indice = new IndicePasta { _raiz = pasta, _estado = estado };
        if (string.IsNullOrWhiteSpace(pasta) || !Directory.Exists(pasta)) return indice;

        // arquivos que o próprio programa gravou: caminho sem extensão → chave
        foreach (var (chave, baseNome) in estado.Baixadas) indice._nossos[baseNome] = chave;

        // tudo o que não está dentro de uma pasta de ano
        var arquivos = new List<string>();
        try
        {
            arquivos.AddRange(Directory.EnumerateFiles(pasta));
            foreach (var sub in Directory.EnumerateDirectories(pasta))
                if (!PastaDeAno.IsMatch(Path.GetFileName(sub))) arquivos.AddRange(Listar(sub));
        }
        catch (Exception e) { Log.Escrever($"Não consegui listar {pasta}: {e.Message}"); }
        indice.Ler(arquivos);

        if (hoje is { } h) for (int d = -2; d <= 0; d++) indice.CarregarMes(h.AddMonths(d));
        return indice;
    }

    private void CarregarMes(DateTimeOffset mes)
    {
        if (_raiz == "" || !_mesesLidos.Add(mes.ToString("yyyy-MM"))) return;
        var pasta = PastasDoMes.Localizar(_raiz, mes);
        if (Directory.Exists(pasta)) Ler(Listar(pasta));
    }

    private static IEnumerable<string> Listar(string pasta)
    {
        var opcoes = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        try { return Directory.EnumerateFiles(pasta, "*", opcoes).ToList(); }
        catch (Exception e) { Log.Escrever($"Não consegui listar {pasta}: {e.Message}"); return Array.Empty<string>(); }
    }

    private void Ler(IEnumerable<string> arquivos)
    {
        var porBase = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var pdfsSemChave = new List<string>();
        foreach (var arquivo in arquivos)
        {
            var ext = Path.GetExtension(arquivo).ToLowerInvariant();
            if (ext is not (".xml" or ".pdf")) continue;
            var nome = Path.GetFileNameWithoutExtension(arquivo);
            if (nome.Contains("cancelamento", StringComparison.OrdinalIgnoreCase) || nome.Contains("evento", StringComparison.OrdinalIgnoreCase)) continue;

            var baseNome = Path.Combine(Path.GetDirectoryName(arquivo)!, nome);
            var chave = DoNome(nome);
            if (chave == null && _nossos.TryGetValue(baseNome, out var c)) chave = c;
            if (chave == null && ext == ".xml") chave = DoConteudo(arquivo, _estado);
            if (chave == null)
            {
                if (ext == ".pdf") pdfsSemChave.Add(arquivo);
                continue;
            }
            porBase[baseNome] = chave;
            if (ext == ".xml") Registrar(chave, xml: arquivo); else Registrar(chave, pdf: arquivo);
        }

        // PDF sem chave no nome, ao lado de um XML com o mesmo nome (o padrão "data - NF - fornecedor")
        foreach (var pdf in pdfsSemChave)
            if (porBase.TryGetValue(Path.ChangeExtension(pdf, null)!, out var chave))
                Registrar(chave, pdf: pdf);
    }

    /// <summary>Chave de acesso no nome do arquivo, conferindo o dígito verificador (para não confundir com outros números).</summary>
    public static string? DoNome(string nome)
    {
        foreach (Match m in ChaveNoNome.Matches(nome))
            if (ChaveValida(m.Value)) return m.Value;
        return null;
    }

    private static string? DoConteudo(string arquivo, Estado estado)
    {
        try
        {
            var info = new FileInfo(arquivo);
            if (estado.ArquivosLidos.TryGetValue(arquivo, out var lido) && lido.Tamanho == info.Length && lido.Modificado == info.LastWriteTimeUtc)
                return lido.Chave == "" ? null : lido.Chave;
            // o Id da NF-e fica logo no começo do arquivo: basta ler o início
            using var fs = new FileStream(arquivo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var buffer = new byte[64 * 1024];
            var n = fs.Read(buffer, 0, buffer.Length);
            var m = ChaveNoXml.Match(Encoding.UTF8.GetString(buffer, 0, n));
            var chave = m.Success ? m.Groups[1].Value : "";
            estado.ArquivosLidos[arquivo] = new ArquivoLido { Chave = chave, Tamanho = info.Length, Modificado = info.LastWriteTimeUtc };
            return chave == "" ? null : chave;
        }
        catch (Exception e)
        {
            Log.Escrever($"Não consegui ler {arquivo}: {e.Message}");
            return null;
        }
    }

    public static bool ChaveValida(string chave)
    {
        if (chave.Length != 44 || !chave.All(char.IsAsciiDigit)) return false;
        int soma = 0, peso = 2;
        for (int i = 42; i >= 0; i--)
        {
            soma += (chave[i] - '0') * peso;
            peso = peso == 9 ? 2 : peso + 1;
        }
        var resto = soma % 11;
        var dv = resto < 2 ? 0 : 11 - resto;
        return chave[43] - '0' == dv;
    }
}
