using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace BaixaNotas;

public record ItemSimulacao(string Data, string Numero, string Emitente, string Valor, string Situacao, string Chave = "");

public class ResultadoSimulacao
{
    public List<ItemSimulacao> Itens { get; } = new();
    public string? Aviso { get; set; }
    public bool ConsultouSefaz { get; set; }
}

/// <summary>
/// Simulação: consulta a SEFAZ e lista as notas disponíveis, sem registrar ciência e sem salvar nada na pasta.
/// Os documentos recebidos ficam guardados (pasta "simulacao") e a busca de verdade os aproveita,
/// para não ter que consultar de novo — a SEFAZ só permite repetir a consulta 1 hora depois.
/// </summary>
public static class Simulacao
{
    private class Cache
    {
        public string Cnpj { get; set; } = "";
        public string NsuInicial { get; set; } = "";
        public string UltNsu { get; set; } = "";
    }

    private static string Pasta => Path.Combine(Locais.Home, "simulacao");
    private static string ArquivoCache => Path.Combine(Pasta, "cache.json");

    private static Cache? CacheValido(Configuracao cfg, Estado estado)
    {
        var c = Json.Ler<Cache>(ArquivoCache);
        return c != null && c.Cnpj == cfg.Cnpj && c.NsuInicial == estado.UltNsu ? c : null;
    }

    public static void Limpar()
    {
        if (Directory.Exists(Pasta)) Directory.Delete(Pasta, true);
    }

    public static async Task<ResultadoSimulacao> RodarAsync(Configuracao cfg, Estado estado, ISefaz sefaz, Action<string> mostrar,
        Func<DateTimeOffset>? relogio = null, CancellationToken ct = default)
    {
        var agora = relogio ?? (() => DateTimeOffset.Now);
        var res = new ResultadoSimulacao();

        var cache = CacheValido(cfg, estado);
        if (cache == null)
        {
            Limpar();
            Directory.CreateDirectory(Pasta);
            cache = new Cache { Cnpj = cfg.Cnpj, NsuInicial = estado.UltNsu, UltNsu = estado.UltNsu };
        }

        if (estado.ProximaConsultaPermitida > agora())
        {
            res.Aviso = $"A SEFAZ só permite uma nova consulta às {estado.ProximaConsultaPermitida:HH:mm}. " +
                        (Documentos(cfg, estado).Any() ? "Abaixo está o resultado da última simulação." : "Tente de novo depois desse horário.");
        }
        else
        {
            res.ConsultouSefaz = true;
            mostrar("Consultando a SEFAZ...");
            for (int pagina = 0; pagina < 200; pagina++)
            {
                var ret = await sefaz.ConsultarNsuAsync(cache.UltNsu, ct);
                Log.Escrever($"[simulação] DistDFe ultNSU={cache.UltNsu}: {ret.CStat} {ret.Motivo} (ult={ret.UltNsu} max={ret.MaxNsu}, {ret.Documentos.Count} docs)");
                var fim = false;
                switch (ret.CStat)
                {
                    case 137:
                        if (!string.IsNullOrEmpty(ret.UltNsu)) cache.UltNsu = ret.UltNsu;
                        fim = true;
                        break;
                    case 138:
                        foreach (var d in ret.Documentos)
                            File.WriteAllText(Path.Combine(Pasta, $"{d.Nsu}_{Formatar.NomeArquivo(d.Schema)}"), d.Xml, new UTF8Encoding(false));
                        cache.UltNsu = ret.UltNsu;
                        fim = string.CompareOrdinal(ret.UltNsu, ret.MaxNsu) >= 0;
                        mostrar($"Recebidos {Directory.GetFiles(Pasta, "*.xsd").Length} documento(s)...");
                        break;
                    case 656:
                        res.Aviso = "A SEFAZ pediu para esperar 1 hora antes de consultar de novo.";
                        fim = true;
                        break;
                    default:
                        throw new ErroSefaz(ret.CStat, ret.Motivo);
                }
                Json.Gravar(ArquivoCache, cache);
                if (fim)
                {
                    estado.ProximaConsultaPermitida = agora() + Executor.IntervaloSefaz;
                    estado.Salvar();
                    break;
                }
            }
        }

        foreach (var d in Documentos(cfg, estado))
        {
            var item = Descrever(d);
            if (item != null) res.Itens.Add(item);
        }
        // a mesma nota pode aparecer como resumo, XML completo e cancelamento: fica a informação mais completa
        var indice = IndicePasta.Construir(cfg.PastaDestino, new Estado { Baixadas = estado.Baixadas, ArquivosLidos = estado.ArquivosLidos });
        var unicos = res.Itens.GroupBy(i => i.Chave != "" ? i.Chave : i.Numero + "|" + i.Emitente)
            .Select(g =>
            {
                var cancel = g.FirstOrDefault(i => i.Situacao.StartsWith("Cancelada"));
                var melhor = g.FirstOrDefault(i => i.Emitente != "" && i.Situacao.StartsWith("XML")) ?? g.FirstOrDefault(i => i.Emitente != "") ?? g.First();
                if (cancel != null) return melhor with { Situacao = "Cancelada pelo fornecedor" };
                if (indice.Completa(melhor.Chave)) return melhor with { Situacao = "Já está na pasta" };
                return melhor;
            })
            .OrderBy(i => DateTime.TryParseExact(i.Data, "dd/MM/yyyy", null, DateTimeStyles.None, out var dt) ? dt : DateTime.MaxValue)
            .ToList();
        res.Itens.Clear();
        res.Itens.AddRange(unicos);
        return res;
    }

    /// <summary>Documentos guardados pela simulação (válidos para o estado atual), em ordem de NSU.</summary>
    public static List<DocumentoDistribuido> Documentos(Configuracao cfg, Estado estado)
    {
        if (CacheValido(cfg, estado) == null) return new();
        return Directory.GetFiles(Pasta).Where(f => !f.EndsWith(".json"))
            .Select(f => Path.GetFileName(f))
            .Select(n => new DocumentoDistribuido(n.Split('_')[0], n[(n.IndexOf('_') + 1)..], File.ReadAllText(Path.Combine(Pasta, n))))
            .OrderBy(d => d.Nsu, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Até onde a simulação chegou (para a busca real continuar dali).</summary>
    public static string? UltNsu(Configuracao cfg, Estado estado) => CacheValido(cfg, estado)?.UltNsu;

    private static ItemSimulacao? Descrever(DocumentoDistribuido d)
    {
        try
        {
            var x = XDocument.Parse(d.Xml);
            string V(string nome) => x.Descendants(Ns.X + nome).FirstOrDefault()?.Value ?? "";
            string Data(string iso) => DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? dt.ToString("dd/MM/yyyy") : "";
            string Num(string chave) => chave.Length == 44 ? int.Parse(chave.Substring(25, 9)).ToString() : "?";
            string Valor(string v) => LeitorNFe.Dinheiro(v);

            if (d.Schema.StartsWith("resNFe"))
            {
                var sit = V("cSitNFe") switch { "3" => "Cancelada", "2" => "Denegada", _ => "Aguardando liberação (ciência)" };
                return new ItemSimulacao(Data(V("dhEmi")), Num(V("chNFe")), V("xNome"), Valor(V("vNF")), sit, V("chNFe"));
            }
            if (d.Schema.StartsWith("procNFe"))
            {
                var emit = x.Descendants(Ns.X + "emit").First().Element(Ns.X + "xNome")?.Value ?? "";
                var ch = (x.Descendants(Ns.X + "infNFe").First().Attribute("Id")?.Value ?? "").Replace("NFe", "");
                return new ItemSimulacao(Data(V("dhEmi")), V("nNF"), emit, Valor(V("vNF")), "XML completo disponível", ch);
            }
            if ((d.Schema.StartsWith("procEventoNFe") || d.Schema.StartsWith("resEvento")) && V("tpEvento") is "110111" or "110112")
                return new ItemSimulacao(Data(V("dhEvento")), Num(V("chNFe")), "", "", "Cancelada pelo fornecedor", V("chNFe"));
        }
        catch (Exception e)
        {
            Log.Escrever($"[simulação] documento {d.Nsu} ilegível: {e.Message}");
        }
        return null;
    }
}
