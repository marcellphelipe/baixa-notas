using System.IO.Compression;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace BaixaNotas;

public record DocumentoDistribuido(string Nsu, string Schema, string Xml);

public record RetornoDistribuicao(int CStat, string Motivo, string UltNsu, string MaxNsu, List<DocumentoDistribuido> Documentos);

public record RetornoEvento(string Chave, int CStat, string Motivo);

public interface ISefaz
{
    Task<RetornoDistribuicao> ConsultarNsuAsync(string ultNsu, CancellationToken ct = default);
    Task<RetornoDistribuicao> ConsultarChaveAsync(string chave, CancellationToken ct = default);
    Task<List<RetornoEvento>> ManifestarCienciaAsync(IReadOnlyList<string> chaves, CancellationToken ct = default);
}

public static class Ns
{
    public const string Nfe = "http://www.portalfiscal.inf.br/nfe";
    public static readonly XNamespace X = Nfe;
}

/// <summary>Monta as mensagens XML (separado do envio, para poder testar e validar contra os XSD oficiais).</summary>
public static class Mensagens
{
    public static string DistDFeNsu(int ambiente, int cUf, string cnpj, string ultNsu) =>
        DistDFe(ambiente, cUf, cnpj, $"<distNSU><ultNSU>{ultNsu.PadLeft(15, '0')}</ultNSU></distNSU>");

    public static string DistDFeChave(int ambiente, int cUf, string cnpj, string chave) =>
        DistDFe(ambiente, cUf, cnpj, $"<consChNFe><chNFe>{chave}</chNFe></consChNFe>");

    private static string DistDFe(int ambiente, int cUf, string cnpj, string consulta) =>
        $"<distDFeInt xmlns=\"{Ns.Nfe}\" versao=\"1.01\">" +
        $"<tpAmb>{ambiente}</tpAmb><cUFAutor>{cUf}</cUFAutor><CNPJ>{cnpj}</CNPJ>{consulta}</distDFeInt>";

    /// <summary>Evento 210210 – Ciência da Operação (manifestação do destinatário), assinado.</summary>
    public static string EventoCiencia(int ambiente, string cnpj, string chave, DateTimeOffset quando, X509Certificate2 cert)
    {
        var id = $"ID210210{chave}01";
        var dh = quando.ToString("yyyy-MM-dd'T'HH:mm:sszzz");
        var xml =
            $"<evento xmlns=\"{Ns.Nfe}\" versao=\"1.00\"><infEvento Id=\"{id}\">" +
            $"<cOrgao>91</cOrgao><tpAmb>{ambiente}</tpAmb><CNPJ>{cnpj}</CNPJ><chNFe>{chave}</chNFe>" +
            $"<dhEvento>{dh}</dhEvento><tpEvento>210210</tpEvento><nSeqEvento>1</nSeqEvento><verEvento>1.00</verEvento>" +
            "<detEvento versao=\"1.00\"><descEvento>Ciencia da Operacao</descEvento></detEvento>" +
            "</infEvento></evento>";
        return Assinatura.Assinar(xml, id, cert);
    }

    public static string EnvEvento(string idLote, IEnumerable<string> eventosAssinados) =>
        $"<envEvento xmlns=\"{Ns.Nfe}\" versao=\"1.00\"><idLote>{idLote}</idLote>{string.Concat(eventosAssinados)}</envEvento>";

    public static string EnvelopeSoap(string corpo) =>
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
        "<soap12:Envelope xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\" " +
        "xmlns:soap12=\"http://www.w3.org/2003/05/soap-envelope\"><soap12:Body>" + corpo + "</soap12:Body></soap12:Envelope>";

    public static RetornoDistribuicao LerRetornoDistribuicao(string respostaSoap)
    {
        var doc = XDocument.Parse(respostaSoap);
        var ret = doc.Descendants(Ns.X + "retDistDFeInt").FirstOrDefault()
                  ?? throw new InvalidDataException("Resposta da SEFAZ sem retDistDFeInt.");
        var docs = new List<DocumentoDistribuido>();
        foreach (var dz in ret.Descendants(Ns.X + "docZip"))
        {
            var bytes = Convert.FromBase64String(dz.Value.Trim());
            using var gz = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
            using var leitor = new StreamReader(gz, Encoding.UTF8);
            docs.Add(new DocumentoDistribuido((string?)dz.Attribute("NSU") ?? "", (string?)dz.Attribute("schema") ?? "", leitor.ReadToEnd()));
        }
        return new RetornoDistribuicao(
            int.Parse((string?)ret.Element(Ns.X + "cStat") ?? "0"),
            (string?)ret.Element(Ns.X + "xMotivo") ?? "",
            (string?)ret.Element(Ns.X + "ultNSU") ?? "",
            (string?)ret.Element(Ns.X + "maxNSU") ?? "",
            docs);
    }

    public static List<RetornoEvento> LerRetornoEvento(string respostaSoap)
    {
        var doc = XDocument.Parse(respostaSoap);
        var ret = doc.Descendants(Ns.X + "retEnvEvento").FirstOrDefault()
                  ?? throw new InvalidDataException("Resposta da SEFAZ sem retEnvEvento.");
        var loteStat = int.Parse((string?)ret.Element(Ns.X + "cStat") ?? "0");
        var lista = ret.Elements(Ns.X + "retEvento").Select(e => e.Element(Ns.X + "infEvento")!)
            .Select(i => new RetornoEvento(
                (string?)i.Element(Ns.X + "chNFe") ?? "",
                int.Parse((string?)i.Element(Ns.X + "cStat") ?? "0"),
                (string?)i.Element(Ns.X + "xMotivo") ?? ""))
            .ToList();
        if (lista.Count == 0)
            throw new ErroSefaz(loteStat, (string?)ret.Element(Ns.X + "xMotivo") ?? "Lote de eventos rejeitado");
        return lista;
    }
}

public class ErroSefaz(int cStat, string motivo) : Exception($"SEFAZ respondeu {cStat}: {motivo}")
{
    public int CStat { get; } = cStat;
}

public static class Assinatura
{
    /// <summary>Assinatura XMLDSig no padrão da NF-e (RSA-SHA1, C14N, enveloped).</summary>
    public static string Assinar(string xml, string id, X509Certificate2 cert)
    {
        var doc = new XmlDocument { PreserveWhitespace = true };
        doc.LoadXml(xml);
        var rsa = cert.GetRSAPrivateKey() ?? throw new ErroAmigavel("O certificado não tem chave privada RSA utilizável.");
        var signed = new SignedXml(doc) { SigningKey = rsa };
        signed.SignedInfo!.SignatureMethod = SignedXml.XmlDsigRSASHA1Url;
        signed.SignedInfo.CanonicalizationMethod = SignedXml.XmlDsigC14NTransformUrl;
        var reference = new Reference("#" + id) { DigestMethod = SignedXml.XmlDsigSHA1Url };
        reference.AddTransform(new XmlDsigEnvelopedSignatureTransform());
        reference.AddTransform(new XmlDsigC14NTransform());
        signed.AddReference(reference);
        var info = new KeyInfo();
        info.AddClause(new KeyInfoX509Data(cert));
        signed.KeyInfo = info;
        signed.ComputeSignature();
        doc.DocumentElement!.AppendChild(doc.ImportNode(signed.GetXml(), true));
        return doc.DocumentElement.OuterXml;
    }
}

/// <summary>Cliente dos web services nacionais (Ambiente Nacional) da NF-e.</summary>
public sealed class SefazHttp : ISefaz, IDisposable
{
    private const string NsDist = "http://www.portalfiscal.inf.br/nfe/wsdl/NFeDistribuicaoDFe";
    private const string NsEvento = "http://www.portalfiscal.inf.br/nfe/wsdl/NFeRecepcaoEvento4";

    private readonly Configuracao _cfg;
    private readonly X509Certificate2 _cert;
    private readonly HttpClient _http;
    private readonly Action<string> _log;

    public SefazHttp(Configuracao cfg, X509Certificate2 cert, Action<string> log)
    {
        _cfg = cfg;
        _cert = cert;
        _log = log;
        var handler = new HttpClientHandler
        {
            ClientCertificateOptions = ClientCertificateOption.Manual,
            SslProtocols = System.Security.Authentication.SslProtocols.Tls12,
            ServerCertificateCustomValidationCallback = ValidarServidor,
        };
        handler.ClientCertificates.Add(cert);
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(90) };
    }

    private string UrlDist => _cfg.Ambiente == 1
        ? "https://www1.nfe.fazenda.gov.br/NFeDistribuicaoDFe/NFeDistribuicaoDFe.asmx"
        : "https://hom1.nfe.fazenda.gov.br/NFeDistribuicaoDFe/NFeDistribuicaoDFe.asmx";

    private string UrlEvento => _cfg.Ambiente == 1
        ? "https://www.nfe.fazenda.gov.br/NFeRecepcaoEvento4/NFeRecepcaoEvento4.asmx"
        : "https://hom1.nfe.fazenda.gov.br/NFeRecepcaoEvento4/NFeRecepcaoEvento4.asmx";

    /// <summary>
    /// Os servidores da SEFAZ usam certificados da ICP-Brasil, cuja raiz nem sempre está instalada no Windows.
    /// Aceita a conexão se o certificado for válido, ou se o único problema for a raiz não confiável
    /// e a raiz for da ICP-Brasil, para um endereço *.fazenda.gov.br.
    /// </summary>
    private bool ValidarServidor(HttpRequestMessage req, X509Certificate2? cert, X509Chain? chain, SslPolicyErrors erros)
    {
        if (erros == SslPolicyErrors.None) return true;
        if (erros != SslPolicyErrors.RemoteCertificateChainErrors || chain == null || cert == null) return false;
        if (req.RequestUri?.Host.EndsWith(".fazenda.gov.br", StringComparison.OrdinalIgnoreCase) != true) return false;
        var soRaizDesconhecida = chain.ChainStatus.All(s =>
            s.Status is X509ChainStatusFlags.UntrustedRoot or X509ChainStatusFlags.PartialChain
                or X509ChainStatusFlags.RevocationStatusUnknown or X509ChainStatusFlags.OfflineRevocation);
        var raiz = chain.ChainElements.Count > 0 ? chain.ChainElements[^1].Certificate.Subject : "";
        var ok = soRaizDesconhecida && raiz.Contains("ICP-Brasil", StringComparison.OrdinalIgnoreCase);
        if (!ok) _log($"Certificado do servidor recusado: {cert.Subject} / raiz {raiz} / {string.Join(",", chain.ChainStatus.Select(s => s.Status))}");
        return ok;
    }

    private int CUf => Ufs.Codigo(_cfg.Uf);

    public Task<RetornoDistribuicao> ConsultarNsuAsync(string ultNsu, CancellationToken ct = default) =>
        Distribuicao(Mensagens.DistDFeNsu(_cfg.Ambiente, CUf, _cfg.Cnpj, ultNsu), ct);

    public Task<RetornoDistribuicao> ConsultarChaveAsync(string chave, CancellationToken ct = default) =>
        Distribuicao(Mensagens.DistDFeChave(_cfg.Ambiente, CUf, _cfg.Cnpj, chave), ct);

    private async Task<RetornoDistribuicao> Distribuicao(string msg, CancellationToken ct)
    {
        var corpo = $"<nfeDistDFeInteresse xmlns=\"{NsDist}\"><nfeDadosMsg>{msg}</nfeDadosMsg></nfeDistDFeInteresse>";
        var resp = await Enviar(UrlDist, NsDist + "/nfeDistDFeInteresse", corpo, ct);
        return Mensagens.LerRetornoDistribuicao(resp);
    }

    public async Task<List<RetornoEvento>> ManifestarCienciaAsync(IReadOnlyList<string> chaves, CancellationToken ct = default)
    {
        // horário de 1 minuto atrás, para não ser recusado se o relógio do PC estiver um pouco adiantado
        var quando = DateTimeOffset.Now.AddMinutes(-1);
        quando = quando.AddTicks(-(quando.Ticks % TimeSpan.TicksPerSecond));
        var eventos = chaves.Select(c => Mensagens.EventoCiencia(_cfg.Ambiente, _cfg.Cnpj, c, quando, _cert));
        var lote = DateTime.Now.ToString("yyMMddHHmmssfff");
        var corpo = $"<nfeDadosMsg xmlns=\"{NsEvento}\">{Mensagens.EnvEvento(lote, eventos)}</nfeDadosMsg>";
        var resp = await Enviar(UrlEvento, NsEvento + "/nfeRecepcaoEvento", corpo, ct);
        return Mensagens.LerRetornoEvento(resp);
    }

    private async Task<string> Enviar(string url, string acao, string corpo, CancellationToken ct)
    {
        Exception? ultimo = null;
        for (int tentativa = 1; tentativa <= 3; tentativa++)
        {
            try
            {
                var content = new StringContent(Mensagens.EnvelopeSoap(corpo), Encoding.UTF8, "application/soap+xml");
                content.Headers.ContentType!.Parameters.Add(new NameValueHeaderValue("action", $"\"{acao}\""));
                using var resp = await _http.PostAsync(url, content, ct);
                var texto = await resp.Content.ReadAsStringAsync(ct);
                if (!resp.IsSuccessStatusCode)
                    throw new HttpRequestException($"HTTP {(int)resp.StatusCode}: {Limitar(texto)}");
                return texto;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                ultimo = e;
                _log($"Falha de conexão com a SEFAZ (tentativa {tentativa}/3): {e.Message}");
                if (tentativa < 3) await Task.Delay(TimeSpan.FromSeconds(30 * tentativa), ct);
            }
        }
        throw new ErroAmigavel(
            "Não consegui falar com a SEFAZ. Confira a internet e tente de novo mais tarde.\n" +
            "Se usar token/cartão (A3), confira se ele está conectado.\nDetalhe: " + ultimo?.Message);
    }

    private static string Limitar(string s) => s.Length > 500 ? s[..500] + "..." : s;

    public void Dispose() => _http.Dispose();
}
