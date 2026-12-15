using System.Globalization;
using System.Xml.Linq;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace BaixaNotas;

/// <summary>
/// Gera o PDF do DANFE a partir do XML autorizado (procNFe), no estilo do DANFE retrato.
/// O documento fiscal válido é o XML; o PDF é a representação para consulta e impressão.
/// </summary>
public static class Danfe
{
    private static readonly CultureInfo Br = new("pt-BR");

    static Danfe()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        if (Environment.GetEnvironmentVariable("BAIXANOTAS_DEBUG_PDF") == "1") QuestPDF.Settings.EnableDetailedLayoutErrors = true;
    }

    public static void GerarPdf(string xmlProcNFe, string caminhoPdf)
    {
        var bytes = GerarBytes(xmlProcNFe);
        var tmp = caminhoPdf + ".tmp";
        File.WriteAllBytes(tmp, bytes);
        File.Move(tmp, caminhoPdf, overwrite: true);
    }

    public static byte[] GerarBytes(string xmlProcNFe)
    {
        var n = new LeitorNFe(XDocument.Parse(xmlProcNFe));
        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(18);
            page.DefaultTextStyle(t => t.FontSize(7));
            page.Content().Column(col =>
            {
                col.Spacing(4);
                col.Item().Element(c => Cabecalho(c, n));
                col.Item().Element(c => Destinatario(c, n));
                if (n.Duplicatas.Count > 0) col.Item().Element(c => Duplicatas(c, n));
                col.Item().Element(c => Impostos(c, n));
                col.Item().Element(c => Transporte(c, n));
                col.Item().Element(c => Produtos(c, n));
                col.Item().Element(c => DadosAdicionais(c, n));
            });
            page.Footer().Row(r =>
            {
                r.RelativeItem().Text("Representação gerada a partir do XML autorizado pela SEFAZ.").FontSize(6).FontColor(Colors.Grey.Darken1);
                r.AutoItem().Text(t =>
                {
                    t.DefaultTextStyle(s => s.FontSize(6));
                    t.Span("Folha ");
                    t.CurrentPageNumber();
                    t.Span("/");
                    t.TotalPages();
                });
            });
        })).GeneratePdf();
    }

    // ---------- blocos ----------

    private static void Cabecalho(IContainer c, LeitorNFe n) => c.Column(col =>
    {
        col.Item().Row(r =>
        {
            r.RelativeItem(4).Border(0.5f).Padding(4).Column(e =>
            {
                e.Item().Text(n.Emit("xNome")).Bold().FontSize(9);
                e.Item().Text(n.EnderecoEmitente);
                e.Item().Text($"Fone: {n.Emit("enderEmit/fone")}");
            });
            r.RelativeItem(2).Border(0.5f).Padding(4).AlignCenter().Column(e =>
            {
                e.Item().AlignCenter().Text("DANFE").Bold().FontSize(12);
                e.Item().AlignCenter().Text("Documento Auxiliar da Nota Fiscal Eletrônica").FontSize(6);
                e.Item().AlignCenter().Text($"0 - Entrada   1 - Saída   [{n.Ide("tpNF")}]");
                e.Item().AlignCenter().Text($"Nº {n.NumeroFormatado}").Bold().FontSize(9);
                e.Item().AlignCenter().Text($"Série {n.Ide("serie").PadLeft(3, '0')}");
            });
            r.RelativeItem(5).Border(0.5f).Padding(4).Column(e =>
            {
                e.Item().Height(34).AlignCenter().Svg(Code128.Svg(n.Chave)).FitArea();
                e.Item().PaddingTop(2).Text("CHAVE DE ACESSO").FontSize(5.5f).FontColor(Colors.Grey.Darken2);
                e.Item().Text(n.ChaveFormatada).Bold().FontSize(8);
                e.Item().Text("Consulta de autenticidade no portal nacional da NF-e www.nfe.fazenda.gov.br/portal ou no site da SEFAZ autorizadora").FontSize(6);
            });
        });
        col.Item().Row(r =>
        {
            Campo(r.RelativeItem(6), "NATUREZA DA OPERAÇÃO", n.Ide("natOp"));
            Campo(r.RelativeItem(5), "PROTOCOLO DE AUTORIZAÇÃO DE USO", n.Protocolo);
        });
        col.Item().Row(r =>
        {
            Campo(r.RelativeItem(), "INSCRIÇÃO ESTADUAL", n.Emit("IE"));
            Campo(r.RelativeItem(), "INSC. ESTADUAL DO SUBST. TRIBUTÁRIO", n.Emit("IEST"));
            Campo(r.RelativeItem(), "CNPJ / CPF", Formatar.Cnpj(n.Emit("CNPJ") + n.Emit("CPF")));
        });
    });

    private static void Destinatario(IContainer c, LeitorNFe n) => Secao(c, "DESTINATÁRIO / REMETENTE", col =>
    {
        col.Item().Row(r =>
        {
            Campo(r.RelativeItem(6), "NOME / RAZÃO SOCIAL", n.Dest("xNome"));
            Campo(r.RelativeItem(3), "CNPJ / CPF", Formatar.Cnpj(n.Dest("CNPJ") + n.Dest("CPF")));
            Campo(r.RelativeItem(2), "DATA DA EMISSÃO", n.Data(n.Ide("dhEmi")));
        });
        col.Item().Row(r =>
        {
            Campo(r.RelativeItem(5), "ENDEREÇO", $"{n.Dest("enderDest/xLgr")}, {n.Dest("enderDest/nro")} {n.Dest("enderDest/xCpl")}".Trim());
            Campo(r.RelativeItem(3), "BAIRRO / DISTRITO", n.Dest("enderDest/xBairro"));
            Campo(r.RelativeItem(1.5f), "CEP", n.Cep(n.Dest("enderDest/CEP")));
            Campo(r.RelativeItem(1.5f), "DATA DA SAÍDA/ENTRADA", n.Data(n.Ide("dhSaiEnt")));
        });
        col.Item().Row(r =>
        {
            Campo(r.RelativeItem(4), "MUNICÍPIO", n.Dest("enderDest/xMun"));
            Campo(r.RelativeItem(1), "UF", n.Dest("enderDest/UF"));
            Campo(r.RelativeItem(3), "FONE / FAX", n.Dest("enderDest/fone"));
            Campo(r.RelativeItem(3), "INSCRIÇÃO ESTADUAL", n.Dest("IE"));
        });
    });

    private static void Duplicatas(IContainer c, LeitorNFe n) => Secao(c, "FATURA / DUPLICATAS", col =>
        col.Item().Border(0.5f).Padding(3).Text(string.Join("     ",
            n.Duplicatas.Select(d => $"{d.Numero}  venc. {d.Vencimento}  R$ {d.Valor}"))));

    private static void Impostos(IContainer c, LeitorNFe n) => Secao(c, "CÁLCULO DO IMPOSTO", col =>
    {
        col.Item().Row(r =>
        {
            Valor(r.RelativeItem(), "BASE DE CÁLC. DO ICMS", n.Tot("vBC"));
            Valor(r.RelativeItem(), "VALOR DO ICMS", n.Tot("vICMS"));
            Valor(r.RelativeItem(), "BASE DE CÁLC. ICMS S.T.", n.Tot("vBCST"));
            Valor(r.RelativeItem(), "VALOR DO ICMS SUBST.", n.Tot("vST"));
            Valor(r.RelativeItem(), "V. APROX. DOS TRIBUTOS", n.Tot("vTotTrib"));
            Valor(r.RelativeItem(), "VALOR TOTAL DOS PRODUTOS", n.Tot("vProd"));
        });
        col.Item().Row(r =>
        {
            Valor(r.RelativeItem(), "VALOR DO FRETE", n.Tot("vFrete"));
            Valor(r.RelativeItem(), "VALOR DO SEGURO", n.Tot("vSeg"));
            Valor(r.RelativeItem(), "DESCONTO", n.Tot("vDesc"));
            Valor(r.RelativeItem(), "OUTRAS DESPESAS", n.Tot("vOutro"));
            Valor(r.RelativeItem(), "VALOR TOTAL DO IPI", n.Tot("vIPI"));
            Valor(r.RelativeItem(), "VALOR TOTAL DA NOTA", n.Tot("vNF"), destaque: true);
        });
    });

    private static void Transporte(IContainer c, LeitorNFe n) => Secao(c, "TRANSPORTADOR / VOLUMES TRANSPORTADOS", col =>
    {
        col.Item().Row(r =>
        {
            Campo(r.RelativeItem(5), "NOME / RAZÃO SOCIAL", n.Transp("transporta/xNome"));
            Campo(r.RelativeItem(3), "FRETE POR CONTA", n.ModFrete);
            Campo(r.RelativeItem(3), "CNPJ / CPF", Formatar.Cnpj(n.Transp("transporta/CNPJ") + n.Transp("transporta/CPF")));
        });
        col.Item().Row(r =>
        {
            Campo(r.RelativeItem(), "QUANTIDADE", n.Transp("vol/qVol"));
            Campo(r.RelativeItem(), "ESPÉCIE", n.Transp("vol/esp"));
            Campo(r.RelativeItem(), "PESO BRUTO", n.Transp("vol/pesoB"));
            Campo(r.RelativeItem(), "PESO LÍQUIDO", n.Transp("vol/pesoL"));
        });
    });

    private static void Produtos(IContainer c, LeitorNFe n) => Secao(c, "DADOS DOS PRODUTOS / SERVIÇOS", col =>
        col.Item().Table(t =>
        {
            t.ColumnsDefinition(cd =>
            {
                cd.RelativeColumn(1.4f); cd.RelativeColumn(4.5f); cd.RelativeColumn(1.1f); cd.RelativeColumn(0.7f);
                cd.RelativeColumn(0.7f); cd.RelativeColumn(0.6f); cd.RelativeColumn(1f); cd.RelativeColumn(1.1f);
                cd.RelativeColumn(1.1f); cd.RelativeColumn(1f); cd.RelativeColumn(1f); cd.RelativeColumn(0.9f);
                cd.RelativeColumn(0.7f); cd.RelativeColumn(0.7f);
            });
            t.Header(h =>
            {
                foreach (var titulo in new[] { "CÓDIGO", "DESCRIÇÃO", "NCM/SH", "CST", "CFOP", "UN", "QUANT.", "V. UNIT.", "V. TOTAL", "BC ICMS", "V. ICMS", "V. IPI", "% ICMS", "% IPI" })
                    h.Cell().Border(0.5f).Background(Colors.Grey.Lighten3).Padding(1.5f).Text(titulo).FontSize(5.5f).Bold();
            });
            foreach (var p in n.Itens)
            {
                Celula(t, p.Codigo); Celula(t, p.Descricao); Celula(t, p.Ncm); Celula(t, p.Cst); Celula(t, p.Cfop);
                Celula(t, p.Unidade); Celula(t, p.Quantidade, true); Celula(t, p.ValorUnitario, true); Celula(t, p.ValorTotal, true);
                Celula(t, p.BaseIcms, true); Celula(t, p.ValorIcms, true); Celula(t, p.ValorIpi, true);
                Celula(t, p.AliqIcms, true); Celula(t, p.AliqIpi, true);
            }
        }));

    private static void DadosAdicionais(IContainer c, LeitorNFe n) => Secao(c, "DADOS ADICIONAIS", col =>
        col.Item().Border(0.5f).Padding(3).MinHeight(40).Column(e =>
        {
            if (n.InfCpl != "") e.Item().Text(n.InfCpl);
            if (n.InfFisco != "") e.Item().Text("Fisco: " + n.InfFisco);
            if (n.InfCpl == "" && n.InfFisco == "") e.Item().Text(" ");
        }));

    // ---------- helpers de layout ----------

    private static void Secao(IContainer c, string titulo, Action<ColumnDescriptor> corpo) => c.Column(col =>
    {
        col.Item().Text(titulo).Bold().FontSize(6.5f);
        corpo(col);
    });

    private static void Campo(IContainer c, string rotulo, string valor) =>
        c.Border(0.5f).PaddingHorizontal(2).PaddingVertical(1).Column(e =>
        {
            e.Item().Text(rotulo).FontSize(5f).FontColor(Colors.Grey.Darken2);
            e.Item().MinHeight(9).Text(valor).FontSize(7.5f);
        });

    private static void Valor(IContainer c, string rotulo, string valor, bool destaque = false) =>
        c.Border(0.5f).PaddingHorizontal(2).PaddingVertical(1).Column(e =>
        {
            e.Item().Text(rotulo).FontSize(5f).FontColor(Colors.Grey.Darken2);
            var t = e.Item().AlignRight().Text(valor).FontSize(destaque ? 8.5f : 7.5f);
            if (destaque) t.Bold();
        });

    private static void Celula(TableDescriptor t, string texto, bool direita = false)
    {
        var cel = t.Cell().BorderHorizontal(0.25f).BorderColor(Colors.Grey.Lighten1).Padding(1.5f);
        (direita ? cel.AlignRight() : cel).Text(texto).FontSize(6f);
    }
}

/// <summary>Lê os campos do procNFe com valores já formatados para o DANFE.</summary>
public class LeitorNFe
{
    private static readonly CultureInfo Br = new("pt-BR");
    private readonly XElement _inf;
    private readonly XElement? _prot;

    public record Item(string Codigo, string Descricao, string Ncm, string Cst, string Cfop, string Unidade, string Quantidade,
        string ValorUnitario, string ValorTotal, string BaseIcms, string ValorIcms, string ValorIpi, string AliqIcms, string AliqIpi);

    public record Duplicata(string Numero, string Vencimento, string Valor);

    public LeitorNFe(XDocument doc)
    {
        _inf = doc.Descendants(Ns.X + "infNFe").First();
        _prot = doc.Descendants(Ns.X + "infProt").FirstOrDefault();
    }

    private static string Caminho(XElement? e, string caminho)
    {
        foreach (var parte in caminho.Split('/'))
        {
            e = e?.Element(Ns.X + parte);
            if (e == null) return "";
        }
        return e?.Value.Trim() ?? "";
    }

    public string Ide(string c) => Caminho(_inf.Element(Ns.X + "ide"), c);
    public string Emit(string c) => Caminho(_inf.Element(Ns.X + "emit"), c);
    public string Dest(string c) => Caminho(_inf.Element(Ns.X + "dest"), c);
    public string Transp(string c) => Caminho(_inf.Element(Ns.X + "transp"), c);
    public string Tot(string c) => Dinheiro(Caminho(_inf.Element(Ns.X + "total")?.Element(Ns.X + "ICMSTot"), c));

    public string Chave => ((string?)_inf.Attribute("Id") ?? "").Replace("NFe", "");
    public string ChaveFormatada => string.Join(" ", Enumerable.Range(0, 11).Select(i => Chave.Length >= i * 4 + 4 ? Chave.Substring(i * 4, 4) : ""));
    public string NumeroFormatado => long.TryParse(Ide("nNF"), out var nn) ? nn.ToString("000\\.000\\.000") : Ide("nNF");

    public string Protocolo => _prot == null ? "" :
        $"{Caminho(_prot, "nProt")}  {Data(Caminho(_prot, "dhRecbto"), comHora: true)}";

    public string EnderecoEmitente
    {
        get
        {
            string E(string x) => Emit("enderEmit/" + x);
            return $"{E("xLgr")}, {E("nro")} {E("xCpl")} - {E("xBairro")} - {E("xMun")}/{E("UF")} - CEP {Cep(E("CEP"))}".Replace("  ", " ");
        }
    }

    public string ModFrete => Transp("modFrete") switch
    {
        "0" => "0 - Emitente", "1" => "1 - Destinatário", "2" => "2 - Terceiros",
        "3" => "3 - Próprio remetente", "4" => "4 - Próprio destinatário", "9" => "9 - Sem frete", var x => x,
    };

    public string InfCpl => Caminho(_inf.Element(Ns.X + "infAdic"), "infCpl");
    public string InfFisco => Caminho(_inf.Element(Ns.X + "infAdic"), "infAdFisco");

    public List<Duplicata> Duplicatas => _inf.Element(Ns.X + "cobr")?.Elements(Ns.X + "dup")
        .Select(d => new Duplicata(Caminho(d, "nDup"), Data(Caminho(d, "dVenc")), Dinheiro(Caminho(d, "vDup")))).ToList() ?? new();

    public List<Item> Itens => _inf.Elements(Ns.X + "det").Select(det =>
    {
        var prod = det.Element(Ns.X + "prod");
        var imp = det.Element(Ns.X + "imposto");
        var icms = imp?.Element(Ns.X + "ICMS")?.Elements().FirstOrDefault();
        var ipi = imp?.Element(Ns.X + "IPI")?.Element(Ns.X + "IPITrib");
        var cst = Caminho(icms, "orig") + (Caminho(icms, "CST") is { Length: > 0 } c ? c : Caminho(icms, "CSOSN"));
        return new Item(
            Caminho(prod, "cProd"), Caminho(prod, "xProd"), Caminho(prod, "NCM"), cst, Caminho(prod, "CFOP"),
            Caminho(prod, "uCom"), Numero(Caminho(prod, "qCom"), 4), Numero(Caminho(prod, "vUnCom"), 4), Dinheiro(Caminho(prod, "vProd")),
            Dinheiro(Caminho(icms, "vBC")), Dinheiro(Caminho(icms, "vICMS")), Dinheiro(Caminho(ipi, "vIPI")),
            Numero(Caminho(icms, "pICMS"), 2), Numero(Caminho(ipi, "pIPI"), 2));
    }).ToList();

    public static string Dinheiro(string v) => Numero(v, 2, vazioComoZero: true);

    public static string Numero(string v, int casas, bool vazioComoZero = false)
    {
        if (string.IsNullOrWhiteSpace(v)) return vazioComoZero ? 0m.ToString("N" + casas, Br) : "";
        return decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d.ToString("N" + casas, Br) : v;
    }

    public string Data(string iso, bool comHora = false)
    {
        if (string.IsNullOrWhiteSpace(iso)) return "";
        if (!DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return iso;
        return comHora ? d.ToString("dd/MM/yyyy HH:mm:ss") : d.ToString("dd/MM/yyyy");
    }

    public string Cep(string cep) => cep.Length == 8 ? $"{cep[..2]}.{cep[2..5]}-{cep[5..]}" : cep;
}
