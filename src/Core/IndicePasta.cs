using System.Text;
using System.Text.RegularExpressions;

namespace BaixaNotas;

/// <summary>
/// Quais notas já estão na pasta de destino (em qualquer subpasta), identificadas pela chave de acesso:
/// pelo nome do arquivo (ex.: "3526...7829.xml", "NFe3526...-nfe.pdf", como o consultadanfe salva),
/// pelos arquivos que o próprio programa gravou, ou lendo o XML.
/// </summary>
public class IndicePasta
{
    public record Arquivos(string? Xml, string? Pdf)
    {
        public bool Completa => Xml != null && Pdf != null;
    }

    private readonly Dictionary<string, Arquivos> _notas = new();

    public int Total => _notas.Count;
    public int Completas => _notas.Values.Count(a => a.Completa);

    public IEnumerable<(string Chave, Arquivos Arquivos)> Todas() => _notas.Select(kv => (kv.Key, kv.Value));
    public Arquivos? Obter(string chave) => _notas.GetValueOrDefault(chave);
    public bool Completa(string chave) => Obter(chave)?.Completa == true;

    public void Registrar(string chave, string? xml = null, string? pdf = null)
    {
        var atual = Obter(chave);
        _notas[chave] = new Arquivos(xml ?? atual?.Xml, pdf ?? atual?.Pdf);
    }

    private static readonly Regex ChaveNoNome = new(@"(?<!\d)\d{44}(?!\d)", RegexOptions.Compiled);
    private static readonly Regex ChaveNoXml = new(@"Id=""NFe(\d{44})""", RegexOptions.Compiled);

    public static IndicePasta Construir(string pasta, Estado estado)
    {
        var indice = new IndicePasta();
        if (string.IsNullOrWhiteSpace(pasta) || !Directory.Exists(pasta)) return indice;

        // arquivos que o próprio programa gravou: caminho sem extensão → chave
        var nossos = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (chave, baseNome) in estado.Baixadas) nossos[baseNome] = chave;

        var porBase = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var pdfsSemChave = new List<string>();
        var lidosAgora = new Dictionary<string, ArquivoLido>(StringComparer.OrdinalIgnoreCase);

        var opcoes = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive };
        foreach (var arquivo in Directory.EnumerateFiles(pasta, "*", opcoes))
        {
            var ext = Path.GetExtension(arquivo).ToLowerInvariant();
            if (ext is not (".xml" or ".pdf")) continue;
            var nome = Path.GetFileNameWithoutExtension(arquivo);
            if (nome.Contains("cancelamento", StringComparison.OrdinalIgnoreCase) || nome.Contains("evento", StringComparison.OrdinalIgnoreCase)) continue;

            var baseNome = Path.Combine(Path.GetDirectoryName(arquivo)!, nome);
            var chave = DoNome(nome);
            if (chave == null && nossos.TryGetValue(baseNome, out var c)) chave = c;
            if (chave == null && ext == ".xml") chave = DoConteudo(arquivo, estado, lidosAgora);
            if (chave == null)
            {
                if (ext == ".pdf") pdfsSemChave.Add(arquivo);
                continue;
            }
            porBase[baseNome] = chave;
            if (ext == ".xml") indice.Registrar(chave, xml: arquivo); else indice.Registrar(chave, pdf: arquivo);
        }

        // PDF sem chave no nome, ao lado de um XML com o mesmo nome (o padrão "data - NF - fornecedor")
        foreach (var pdf in pdfsSemChave)
            if (porBase.TryGetValue(Path.ChangeExtension(pdf, null)!, out var chave))
                indice.Registrar(chave, pdf: pdf);

        estado.ArquivosLidos = lidosAgora;
        return indice;
    }

    /// <summary>Chave de acesso no nome do arquivo, conferindo o dígito verificador (para não confundir com outros números).</summary>
    public static string? DoNome(string nome)
    {
        foreach (Match m in ChaveNoNome.Matches(nome))
            if (ChaveValida(m.Value)) return m.Value;
        return null;
    }

    private static string? DoConteudo(string arquivo, Estado estado, Dictionary<string, ArquivoLido> lidosAgora)
    {
        try
        {
            var info = new FileInfo(arquivo);
            if (estado.ArquivosLidos.TryGetValue(arquivo, out var lido) && lido.Tamanho == info.Length && lido.Modificado == info.LastWriteTimeUtc)
            {
                lidosAgora[arquivo] = lido;
                return lido.Chave == "" ? null : lido.Chave;
            }
            // o Id da NF-e fica logo no começo do arquivo: basta ler o início
            using var fs = new FileStream(arquivo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var buffer = new byte[64 * 1024];
            var n = fs.Read(buffer, 0, buffer.Length);
            var m = ChaveNoXml.Match(Encoding.UTF8.GetString(buffer, 0, n));
            var chave = m.Success ? m.Groups[1].Value : "";
            lidosAgora[arquivo] = new ArquivoLido { Chave = chave, Tamanho = info.Length, Modificado = info.LastWriteTimeUtc };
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
