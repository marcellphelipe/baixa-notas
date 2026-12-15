using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Xml;
using System.Xml.Schema;
using BaixaNotas;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace BaixaNotas.Testes;

public class Ambiente : IDisposable
{
    public string Home { get; } = Directory.CreateTempSubdirectory("baixanotas-home-").FullName;
    public string Pasta { get; } = Directory.CreateTempSubdirectory("baixanotas-drive-").FullName;

    public Ambiente() => Environment.SetEnvironmentVariable("BAIXANOTAS_HOME", Home);

    public Configuracao Cfg => new() { Cnpj = "11222333000181", Uf = "SP", PastaDestino = Pasta, MaxCiclos = 3, EsperarLiberacao = true };

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("BAIXANOTAS_HOME", null);
        Directory.Delete(Home, true);
        Directory.Delete(Pasta, true);
    }
}

public static class Dados
{
    public static string Dir => Path.Combine(AppContext.BaseDirectory, "dados");
    public static string ProcNFe => File.ReadAllText(Path.Combine(Dir, "procNFe_exemplo.xml"));
    public const string ChaveExemplo = "43180906929383000163550010000000261000010301";
    public const string ChaveCancelada = "35261111222333000181550010002898771123456781";

    public static string ResNFe(string chave, string sit = "1", string nome = "UMA RAZAO SOCIAL DE TESTE QUALQUER") =>
        $"<resNFe xmlns=\"{Ns.Nfe}\" versao=\"1.01\"><chNFe>{chave}</chNFe><CNPJ>06929383000163</CNPJ><xNome>{nome}</xNome>" +
        "<IE>123</IE><dhEmi>2018-09-25T00:00:00-03:00</dhEmi><tpNF>1</tpNF><vNF>137.80</vNF><digVal>abc=</digVal>" +
        $"<dhRecbto>2018-09-25T10:00:00-03:00</dhRecbto><nProt>143180000000001</nProt><cSitNFe>{sit}</cSitNFe></resNFe>";

    public static string Cancelamento(string chave) =>
        $"<procEventoNFe xmlns=\"{Ns.Nfe}\" versao=\"1.00\"><evento versao=\"1.00\"><infEvento Id=\"ID110111{chave}01\">" +
        $"<cOrgao>43</cOrgao><tpAmb>1</tpAmb><CNPJ>06929383000163</CNPJ><chNFe>{chave}</chNFe><dhEvento>2018-09-26T10:00:00-03:00</dhEvento>" +
        "<tpEvento>110111</tpEvento><nSeqEvento>1</nSeqEvento><verEvento>1.00</verEvento><detEvento versao=\"1.00\"><descEvento>Cancelamento</descEvento>" +
        "<nProt>143180000000001</nProt><xJust>Erro na emissao da nota</xJust></detEvento></infEvento></evento></procEventoNFe>";

    public static X509Certificate2 CertificadoTeste()
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=EMPRESA TESTE LTDA:11222333000181, O=ICP-Brasil, C=BR", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var c = req.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(1));
        return new X509Certificate2(c.Export(X509ContentType.Pfx, "x"), "x", X509KeyStorageFlags.Exportable);
    }
}

/// <summary>SEFAZ de mentira: devolve respostas programadas e registra as chamadas.</summary>
public class SefazFalsa : ISefaz
{
    public Queue<Func<string, RetornoDistribuicao>> RespostasNsu { get; } = new();
    public Dictionary<string, RetornoDistribuicao> RespostasChave { get; } = new();
    public List<string> Chamadas { get; } = new();
    public int CStatCiencia { get; set; } = 135;

    public Task<RetornoDistribuicao> ConsultarNsuAsync(string ultNsu, CancellationToken ct = default)
    {
        Chamadas.Add("nsu:" + ultNsu);
        return Task.FromResult(RespostasNsu.Count > 0 ? RespostasNsu.Dequeue()(ultNsu) : Vazio(ultNsu));
    }

    public Task<RetornoDistribuicao> ConsultarChaveAsync(string chave, CancellationToken ct = default)
    {
        Chamadas.Add("chave:" + chave);
        return Task.FromResult(RespostasChave.TryGetValue(chave, out var r) ? r : new RetornoDistribuicao(137, "Nenhum documento", "", "", new()));
    }

    public Task<List<RetornoEvento>> ManifestarCienciaAsync(IReadOnlyList<string> chaves, CancellationToken ct = default)
    {
        Chamadas.Add("ciencia:" + string.Join(",", chaves));
        return Task.FromResult(chaves.Select(c => new RetornoEvento(c, CStatCiencia, "Evento registrado")).ToList());
    }

    public static RetornoDistribuicao Vazio(string ult) => new(137, "Nenhum documento localizado", ult, ult, new());

    public static RetornoDistribuicao Docs(string ult, string max, params DocumentoDistribuido[] docs) =>
        new(138, "Documento(s) localizado(s)", ult, max, docs.ToList());
}

public class Relogio
{
    public DateTimeOffset Agora { get; set; } = new(2026, 12, 15, 8, 0, 0, TimeSpan.FromHours(-3));
    public List<TimeSpan> Esperas { get; } = new();

    public Task Esperar(TimeSpan t, CancellationToken _)
    {
        Esperas.Add(t);
        Agora += t;
        return Task.CompletedTask;
    }
}

public class FluxoTestes
{
    private static Executor Criar(Configuracao cfg, Estado estado, SefazFalsa sefaz, Relogio r, List<string>? msgs = null) =>
        new(cfg, estado, sefaz, m => msgs?.Add(m), () => r.Agora, r.Esperar);

    [Fact]
    public async Task Fluxo_completo_resumo_ciencia_espera_e_download()
    {
        using var amb = new Ambiente();
        var sefaz = new SefazFalsa();
        var relogio = new Relogio();
        var estado = new Estado();

        // 1ª consulta: um resumo de nota normal e um de nota cancelada
        sefaz.RespostasNsu.Enqueue(_ => SefazFalsa.Docs("000000000000002", "000000000000002",
            new DocumentoDistribuido("000000000000001", "resNFe_v1.01.xsd", Dados.ResNFe(Dados.ChaveExemplo)),
            new DocumentoDistribuido("000000000000002", "resNFe_v1.01.xsd", Dados.ResNFe(Dados.ChaveCancelada, "3", "OUTRO FORNECEDOR"))));
        // 2ª consulta (1 hora depois): XML completo liberado
        sefaz.RespostasNsu.Enqueue(_ => SefazFalsa.Docs("000000000000003", "000000000000003",
            new DocumentoDistribuido("000000000000003", "procNFe_v4.00.xsd", Dados.ProcNFe)));

        var msgs = new List<string>();
        var resumo = await Criar(amb.Cfg, estado, sefaz, relogio, msgs).RodarAsync();

        Assert.Equal(new[]
        {
            "nsu:000000000000000",
            "ciencia:" + Dados.ChaveExemplo, // a cancelada não recebe ciência
            "nsu:000000000000002",
        }, sefaz.Chamadas);
        Assert.Single(relogio.Esperas);
        Assert.Equal(Executor.IntervaloSefaz, relogio.Esperas[0]);

        var pasta = Path.Combine(amb.Pasta, "2018", "09 - NF SETEMBRO 18");
        var baseNome = Path.Combine(pasta, "2018-09-25 - NF 26 - UMA RAZAO SOCIAL DE TESTE QUALQUER");
        Assert.True(File.Exists(baseNome + ".xml"));
        Assert.True(File.Exists(baseNome + ".pdf"));
        Assert.Equal(Dados.ProcNFe, File.ReadAllText(baseNome + ".xml"));
        Assert.StartsWith("%PDF", File.ReadAllText(baseNome + ".pdf"));

        Assert.Single(resumo.NotasSalvas);
        Assert.Single(resumo.Canceladas);
        Assert.Equal(0, resumo.AindaPendentes);
        Assert.Empty(resumo.Avisos);
        Assert.Contains(resumo.Itens, i => i.Tipo == TipoItem.Salva && i.Numero == "26" && i.Valor == 500m);
        Assert.Contains(resumo.Itens, i => i.Tipo == TipoItem.Cancelada && i.Numero == "289877");

        // estado persistido em disco
        var salvo = Estado.Carregar();
        Assert.Equal("000000000000003", salvo.UltNsu);
        Assert.Empty(salvo.Pendentes);
        Assert.Equal(baseNome, salvo.Baixadas[Dados.ChaveExemplo]);
        Assert.Equal(relogio.Agora + Executor.IntervaloSefaz, salvo.ProximaConsultaPermitida);
    }

    [Fact]
    public async Task Respeita_intervalo_da_sefaz_ao_abrir_de_novo()
    {
        using var amb = new Ambiente();
        var relogio = new Relogio();
        var estado = new Estado { ProximaConsultaPermitida = relogio.Agora.AddMinutes(20) };
        var sefaz = new SefazFalsa();
        await Criar(amb.Cfg, estado, sefaz, relogio).RodarAsync();
        Assert.Equal(TimeSpan.FromMinutes(20), relogio.Esperas[0]);
        Assert.Single(sefaz.Chamadas);
    }

    [Fact]
    public async Task Consumo_indevido_656_nao_quebra_e_bloqueia_1_hora()
    {
        using var amb = new Ambiente();
        var relogio = new Relogio();
        var estado = new Estado();
        var sefaz = new SefazFalsa();
        sefaz.RespostasNsu.Enqueue(_ => new RetornoDistribuicao(656, "Consumo Indevido", "", "", new()));
        var resumo = await Criar(amb.Cfg, estado, sefaz, relogio).RodarAsync();
        Assert.Single(resumo.Avisos);
        Assert.Equal(relogio.Agora + Executor.IntervaloSefaz, estado.ProximaConsultaPermitida);
    }

    [Fact]
    public async Task Pagina_ate_alcancar_maxNSU()
    {
        using var amb = new Ambiente();
        var sefaz = new SefazFalsa();
        sefaz.RespostasNsu.Enqueue(_ => SefazFalsa.Docs("000000000000050", "000000000000120"));
        sefaz.RespostasNsu.Enqueue(_ => SefazFalsa.Docs("000000000000100", "000000000000120"));
        sefaz.RespostasNsu.Enqueue(_ => SefazFalsa.Docs("000000000000120", "000000000000120"));
        var estado = new Estado();
        await Criar(amb.Cfg, estado, sefaz, new Relogio()).RodarAsync();
        Assert.Equal(new[] { "nsu:000000000000000", "nsu:000000000000050", "nsu:000000000000100" }, sefaz.Chamadas);
        Assert.Equal("000000000000120", estado.UltNsu);
    }

    [Fact]
    public async Task Consulta_por_chave_quando_xml_nao_vem_na_fila()
    {
        using var amb = new Ambiente();
        var sefaz = new SefazFalsa();
        sefaz.RespostasNsu.Enqueue(_ => SefazFalsa.Docs("000000000000001", "000000000000001",
            new DocumentoDistribuido("000000000000001", "resNFe_v1.01.xsd", Dados.ResNFe(Dados.ChaveExemplo))));
        sefaz.RespostasChave[Dados.ChaveExemplo] = SefazFalsa.Docs("", "", new DocumentoDistribuido("0", "procNFe_v4.00.xsd", Dados.ProcNFe));
        var resumo = await Criar(amb.Cfg, new Estado(), sefaz, new Relogio()).RodarAsync();
        Assert.Contains("chave:" + Dados.ChaveExemplo, sefaz.Chamadas);
        Assert.Single(resumo.NotasSalvas);
        Assert.Equal(0, resumo.AindaPendentes);
    }

    [Fact]
    public async Task Sem_esperar_nao_fica_aberto_aguardando_a_sefaz()
    {
        using var amb = new Ambiente();
        var cfg = amb.Cfg; cfg.EsperarLiberacao = false;
        var relogio = new Relogio();
        var estado = new Estado { ProximaConsultaPermitida = relogio.Agora.AddMinutes(20) };
        var sefaz = new SefazFalsa();
        var msgs = new List<string>();
        await Criar(cfg, estado, sefaz, relogio, msgs).RodarAsync();
        Assert.Empty(relogio.Esperas);
        Assert.DoesNotContain(sefaz.Chamadas, c => c.StartsWith("nsu"));
        Assert.Contains(msgs, m => m.Contains("próxima vez"));
    }

    [Fact]
    public async Task Para_de_esperar_depois_do_maximo_de_ciclos()
    {
        using var amb = new Ambiente();
        var sefaz = new SefazFalsa();
        sefaz.RespostasNsu.Enqueue(_ => SefazFalsa.Docs("000000000000001", "000000000000001",
            new DocumentoDistribuido("000000000000001", "resNFe_v1.01.xsd", Dados.ResNFe(Dados.ChaveExemplo))));
        var relogio = new Relogio();
        var resumo = await Criar(amb.Cfg, new Estado(), sefaz, relogio).RodarAsync();
        Assert.Equal(2, relogio.Esperas.Count); // 3 ciclos = 2 esperas
        Assert.Equal(1, resumo.AindaPendentes);
        Assert.Contains(resumo.Itens, i => i.Tipo == TipoItem.Pendente && i.Valor == 137.80m);
    }

    [Fact]
    public async Task Ciencia_recusada_vira_aviso()
    {
        using var amb = new Ambiente();
        var sefaz = new SefazFalsa { CStatCiencia = 650 };
        sefaz.RespostasNsu.Enqueue(_ => SefazFalsa.Docs("000000000000001", "000000000000001",
            new DocumentoDistribuido("000000000000001", "resNFe_v1.01.xsd", Dados.ResNFe(Dados.ChaveExemplo))));
        var resumo = await Criar(amb.Cfg, new Estado(), sefaz, new Relogio()).RodarAsync();
        Assert.Contains(resumo.Avisos, a => a.Contains("650"));
    }

    [Fact]
    public async Task Cancelamento_de_nota_ja_baixada_salva_evento_ao_lado()
    {
        using var amb = new Ambiente();
        var sefaz = new SefazFalsa();
        sefaz.RespostasNsu.Enqueue(_ => SefazFalsa.Docs("000000000000002", "000000000000002",
            new DocumentoDistribuido("000000000000001", "procNFe_v4.00.xsd", Dados.ProcNFe),
            new DocumentoDistribuido("000000000000002", "procEventoNFe_v1.00.xsd", Dados.Cancelamento(Dados.ChaveExemplo))));
        var resumo = await Criar(amb.Cfg, new Estado(), sefaz, new Relogio()).RodarAsync();
        var arquivo = Path.Combine(amb.Pasta, "2018", "09 - NF SETEMBRO 18", "2018-09-25 - NF 26 - UMA RAZAO SOCIAL DE TESTE QUALQUER - CANCELAMENTO.xml");
        Assert.True(File.Exists(arquivo));
        Assert.Single(resumo.Canceladas);
    }

    [Fact]
    public async Task Documento_estragado_e_guardado_e_nao_para_o_programa()
    {
        using var amb = new Ambiente();
        var sefaz = new SefazFalsa();
        sefaz.RespostasNsu.Enqueue(_ => SefazFalsa.Docs("000000000000002", "000000000000002",
            new DocumentoDistribuido("000000000000001", "procNFe_v4.00.xsd", "<isso nao e xml"),
            new DocumentoDistribuido("000000000000002", "procNFe_v4.00.xsd", Dados.ProcNFe)));
        var resumo = await Criar(amb.Cfg, new Estado(), sefaz, new Relogio()).RodarAsync();
        Assert.Single(resumo.NotasSalvas);
        Assert.Single(resumo.Avisos);
        Assert.True(File.Exists(Path.Combine(amb.Home, "nao-processados", "000000000000001-procNFe_v4.00.xsd.xml")));
    }

    [Fact]
    public async Task Nao_duplica_nota_ja_baixada()
    {
        using var amb = new Ambiente();
        var sefaz = new SefazFalsa();
        var doc = new DocumentoDistribuido("000000000000001", "procNFe_v4.00.xsd", Dados.ProcNFe);
        sefaz.RespostasNsu.Enqueue(_ => SefazFalsa.Docs("000000000000001", "000000000000002", doc));
        sefaz.RespostasNsu.Enqueue(_ => SefazFalsa.Docs("000000000000002", "000000000000002",
            doc, new DocumentoDistribuido("000000000000002", "resNFe_v1.01.xsd", Dados.ResNFe(Dados.ChaveExemplo))));
        var resumo = await Criar(amb.Cfg, new Estado(), sefaz, new Relogio()).RodarAsync();
        Assert.Single(resumo.NotasSalvas);
        Assert.Equal(0, resumo.AindaPendentes);
        Assert.DoesNotContain(sefaz.Chamadas, c => c.StartsWith("ciencia"));
    }
}

public class PastaTestes
{
    private static Executor Criar(Configuracao cfg, Estado estado, SefazFalsa sefaz) =>
        new(cfg, estado, sefaz, _ => { }, () => new Relogio().Agora, new Relogio().Esperar);

    private static string Escrever(string pasta, string relativo, string conteudo)
    {
        var caminho = Path.Combine(pasta, relativo);
        Directory.CreateDirectory(Path.GetDirectoryName(caminho)!);
        File.WriteAllText(caminho, conteudo);
        return caminho;
    }

    [Fact]
    public void Chaves_de_teste_sao_validas()
    {
        Assert.True(IndicePasta.ChaveValida(Dados.ChaveExemplo));
        Assert.True(IndicePasta.ChaveValida(Dados.ChaveCancelada));
        Assert.False(IndicePasta.ChaveValida(Dados.ChaveExemplo[..43] + "9"));
    }

    [Fact]
    public async Task Nota_baixada_a_mao_pelo_site_nao_e_baixada_de_novo_nem_recebe_ciencia()
    {
        using var amb = new Ambiente();
        // como o consultadanfe salva: chave no nome
        Escrever(amb.Pasta, $"baixadas a mao/{Dados.ChaveExemplo}.xml", Dados.ProcNFe);
        Escrever(amb.Pasta, $"baixadas a mao/{Dados.ChaveExemplo}.pdf", "%PDF-falso");
        var sefaz = new SefazFalsa();
        sefaz.RespostasNsu.Enqueue(_ => SefazFalsa.Docs("000000000000002", "000000000000002",
            new DocumentoDistribuido("000000000000001", "resNFe_v1.01.xsd", Dados.ResNFe(Dados.ChaveExemplo)),
            new DocumentoDistribuido("000000000000002", "procNFe_v4.00.xsd", Dados.ProcNFe)));
        var resumo = await Criar(amb.Cfg, new Estado(), sefaz).RodarAsync();

        Assert.Empty(resumo.NotasSalvas);
        Assert.DoesNotContain(sefaz.Chamadas, c => c.StartsWith("ciencia"));
        Assert.False(Directory.Exists(Path.Combine(amb.Pasta, "2018")));
        Assert.Equal(0, resumo.AindaPendentes);
    }

    [Fact]
    public async Task Le_a_chave_de_dentro_do_xml_quando_o_nome_nao_tem()
    {
        using var amb = new Ambiente();
        Escrever(amb.Pasta, "2018/09 - Setembro/nota do fornecedor.xml", Dados.ProcNFe);
        Escrever(amb.Pasta, "2018/09 - Setembro/nota do fornecedor.pdf", "%PDF-falso");
        var sefaz = new SefazFalsa();
        sefaz.RespostasNsu.Enqueue(_ => SefazFalsa.Docs("000000000000001", "000000000000001",
            new DocumentoDistribuido("000000000000001", "procNFe_v4.00.xsd", Dados.ProcNFe)));
        var estado = new Estado(); // estado perdido: só a pasta diz o que já existe
        var resumo = await Criar(amb.Cfg, estado, sefaz).RodarAsync();
        Assert.Empty(resumo.NotasSalvas);
        Assert.Equal(2, Directory.GetFiles(amb.Pasta, "*", SearchOption.AllDirectories).Length);
        Assert.Single(estado.ArquivosLidos); // guardou o que leu, para não reler
    }

    [Fact]
    public async Task Nao_le_pastas_de_meses_antigos_sem_necessidade()
    {
        using var amb = new Ambiente();
        var antigo = Escrever(amb.Pasta, "2020/03 - NF MARÇO 20/nota velha.xml", Dados.ProcNFe);
        var estado = new Estado();
        await Criar(amb.Cfg, estado, new SefazFalsa()).RodarAsync();
        Assert.False(estado.ArquivosLidos.ContainsKey(antigo)); // nem abriu o arquivo
    }

    [Fact]
    public async Task So_o_pdf_na_pasta_salva_o_xml_ao_lado()
    {
        using var amb = new Ambiente();
        var pdf = Escrever(amb.Pasta, $"NFe{Dados.ChaveExemplo}-nfe.pdf", "%PDF-falso");
        var sefaz = new SefazFalsa();
        sefaz.RespostasNsu.Enqueue(_ => SefazFalsa.Docs("000000000000001", "000000000000001",
            new DocumentoDistribuido("000000000000001", "procNFe_v4.00.xsd", Dados.ProcNFe)));
        var resumo = await Criar(amb.Cfg, new Estado(), sefaz).RodarAsync();
        Assert.True(File.Exists(Path.ChangeExtension(pdf, ".xml")));
        Assert.Equal("%PDF-falso", File.ReadAllText(pdf)); // não mexe no PDF existente
        Assert.Contains(resumo.NotasSalvas, n => n.Contains("XML que faltava"));
        Assert.Equal(2, Directory.GetFiles(amb.Pasta, "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public async Task So_o_xml_na_pasta_gera_o_pdf_ao_lado_sem_consultar_a_sefaz()
    {
        using var amb = new Ambiente();
        var xml = Escrever(amb.Pasta, $"{Dados.ChaveExemplo}.xml", Dados.ProcNFe);
        var resumo = await Criar(amb.Cfg, new Estado(), new SefazFalsa()).RodarAsync();
        Assert.StartsWith("%PDF", File.ReadAllText(Path.ChangeExtension(xml, ".pdf")));
        Assert.Contains(resumo.NotasSalvas, n => n.Contains("PDF que faltava"));
    }

    [Fact]
    public async Task Arquivo_de_cancelamento_nao_conta_como_nota()
    {
        using var amb = new Ambiente();
        Escrever(amb.Pasta, "x - CANCELAMENTO.xml", Dados.Cancelamento(Dados.ChaveExemplo));
        var sefaz = new SefazFalsa();
        sefaz.RespostasNsu.Enqueue(_ => SefazFalsa.Docs("000000000000001", "000000000000001",
            new DocumentoDistribuido("000000000000001", "procNFe_v4.00.xsd", Dados.ProcNFe)));
        var resumo = await Criar(amb.Cfg, new Estado(), sefaz).RodarAsync();
        Assert.Single(resumo.NotasSalvas);
    }

    [Fact]
    public async Task Simulacao_marca_notas_que_ja_estao_na_pasta()
    {
        using var amb = new Ambiente();
        Escrever(amb.Pasta, $"{Dados.ChaveExemplo}.xml", Dados.ProcNFe);
        Escrever(amb.Pasta, $"{Dados.ChaveExemplo}.pdf", "%PDF-falso");
        var sefaz = new SefazFalsa();
        sefaz.RespostasNsu.Enqueue(_ => SefazFalsa.Docs("000000000000002", "000000000000002",
            new DocumentoDistribuido("000000000000001", "procNFe_v4.00.xsd", Dados.ProcNFe),
            new DocumentoDistribuido("000000000000002", "resNFe_v1.01.xsd", Dados.ResNFe(Dados.ChaveCancelada, "1", "FORNECEDOR A"))));
        var res = await Simulacao.RodarAsync(amb.Cfg, new Estado(), sefaz, _ => { });
        Assert.Contains(res.Itens, i => i.Numero == "26" && i.Situacao == "Já está na pasta");
        Assert.Contains(res.Itens, i => i.Numero == "289877" && i.Situacao.StartsWith("Aguardando"));
    }
}

public class PastasDoMesTestes
{
    [Fact]
    public void Cria_no_padrao_do_escritorio_quando_nao_existe()
    {
        using var amb = new Ambiente();
        var d = new DateTimeOffset(2026, 3, 5, 10, 0, 0, TimeSpan.FromHours(-3));
        Assert.Equal(Path.Combine(amb.Pasta, "2026", "03 - NF MARÇO 26"), PastasDoMes.Localizar(amb.Pasta, d));
    }

    [Fact]
    public void Reaproveita_pastas_existentes_mesmo_com_nome_diferente()
    {
        using var amb = new Ambiente();
        foreach (var n in new[] { "01 - NF JANEIRO 26", "05 - NF MAIO DE 26", "06 - NG JUNHO 26", "11 - NF NOVEMBRO 26", "12 - NF DEZEMBRO 26" })
            Directory.CreateDirectory(Path.Combine(amb.Pasta, "2026", n));
        DateTimeOffset Mes(int m) => new(2026, m, 10, 0, 0, 0, TimeSpan.FromHours(-3));
        Assert.EndsWith("05 - NF MAIO DE 26", PastasDoMes.Localizar(amb.Pasta, Mes(5)));
        Assert.EndsWith("06 - NG JUNHO 26", PastasDoMes.Localizar(amb.Pasta, Mes(6)));
        Assert.EndsWith("01 - NF JANEIRO 26", PastasDoMes.Localizar(amb.Pasta, Mes(1)));   // "1" não confunde com 11 ou 12
        Assert.EndsWith("11 - NF NOVEMBRO 26", PastasDoMes.Localizar(amb.Pasta, Mes(11)));
        Assert.EndsWith("02 - NF FEVEREIRO 26", PastasDoMes.Localizar(amb.Pasta, Mes(2))); // não existe: padrão
    }

    [Fact]
    public async Task Nota_vai_para_a_pasta_do_mes_que_ja_existe()
    {
        using var amb = new Ambiente();
        var existente = Directory.CreateDirectory(Path.Combine(amb.Pasta, "2018", "09 - NG SETEMBRO DE 18")).FullName;
        var sefaz = new SefazFalsa();
        sefaz.RespostasNsu.Enqueue(_ => SefazFalsa.Docs("000000000000001", "000000000000001",
            new DocumentoDistribuido("000000000000001", "procNFe_v4.00.xsd", Dados.ProcNFe)));
        await new Executor(amb.Cfg, new Estado(), sefaz, _ => { }, () => new Relogio().Agora, new Relogio().Esperar).RodarAsync();
        Assert.Equal(2, Directory.GetFiles(existente).Length);
        Assert.Single(Directory.GetDirectories(Path.Combine(amb.Pasta, "2018")));
    }
}

public class SimulacaoTestes
{
    [Fact]
    public async Task Simulacao_lista_notas_sem_ciencia_e_sem_salvar_na_pasta()
    {
        using var amb = new Ambiente();
        var sefaz = new SefazFalsa();
        sefaz.RespostasNsu.Enqueue(_ => SefazFalsa.Docs("000000000000003", "000000000000003",
            new DocumentoDistribuido("000000000000001", "resNFe_v1.01.xsd", Dados.ResNFe(Dados.ChaveCancelada, "1", "FORNECEDOR A")),
            new DocumentoDistribuido("000000000000002", "procNFe_v4.00.xsd", Dados.ProcNFe),
            new DocumentoDistribuido("000000000000003", "resNFe_v1.01.xsd", Dados.ResNFe(Dados.ChaveExemplo))));
        var relogio = new Relogio();
        var estado = new Estado();
        var res = await Simulacao.RodarAsync(amb.Cfg, estado, sefaz, _ => { }, () => relogio.Agora);

        Assert.Equal(2, res.Itens.Count); // a nota de exemplo aparece uma vez só (resumo + XML)
        Assert.Contains(res.Itens, i => i.Numero == "289877" && i.Situacao.StartsWith("Aguardando") && i.Valor == "137,80");
        Assert.Contains(res.Itens, i => i.Numero == "26" && i.Situacao.StartsWith("XML"));
        Assert.DoesNotContain(sefaz.Chamadas, c => c.StartsWith("ciencia"));
        Assert.Empty(Directory.GetFileSystemEntries(amb.Pasta));
        Assert.Equal("000000000000000", Estado.Carregar().UltNsu); // não avança o estado real
        Assert.Equal(relogio.Agora + Executor.IntervaloSefaz, Estado.Carregar().ProximaConsultaPermitida);
    }

    [Fact]
    public async Task Busca_real_aproveita_simulacao_sem_consultar_de_novo()
    {
        using var amb = new Ambiente();
        var sefaz = new SefazFalsa();
        sefaz.RespostasNsu.Enqueue(_ => SefazFalsa.Docs("000000000000002", "000000000000002",
            new DocumentoDistribuido("000000000000001", "resNFe_v1.01.xsd", Dados.ResNFe(Dados.ChaveCancelada, "1", "FORNECEDOR A")),
            new DocumentoDistribuido("000000000000002", "procNFe_v4.00.xsd", Dados.ProcNFe)));
        var relogio = new Relogio();
        var estado = new Estado();
        await Simulacao.RodarAsync(amb.Cfg, estado, sefaz, _ => { }, () => relogio.Agora);
        sefaz.Chamadas.Clear();

        // 5 minutos depois, a busca de verdade
        relogio.Agora += TimeSpan.FromMinutes(5);
        var resumo = await new Executor(amb.Cfg, estado, sefaz, _ => { }, () => relogio.Agora, relogio.Esperar).RodarAsync();

        Assert.Equal("ciencia:" + Dados.ChaveCancelada, sefaz.Chamadas[0]); // ciência na hora, sem consultar de novo
        Assert.Equal("nsu:000000000000002", sefaz.Chamadas[1]);              // só depois do intervalo, continuando da simulação
        Assert.Equal(TimeSpan.FromMinutes(56), relogio.Esperas[0]);
        Assert.Contains(resumo.NotasSalvas, n => n.StartsWith("NF 26"));
        Assert.False(Directory.Exists(Path.Combine(amb.Home, "simulacao")));
    }

    [Fact]
    public async Task Simulacao_bloqueada_avisa_horario()
    {
        using var amb = new Ambiente();
        var relogio = new Relogio();
        var estado = new Estado { ProximaConsultaPermitida = relogio.Agora.AddMinutes(30) };
        var sefaz = new SefazFalsa();
        var res = await Simulacao.RodarAsync(amb.Cfg, estado, sefaz, _ => { }, () => relogio.Agora);
        Assert.False(res.ConsultouSefaz);
        Assert.Contains("08:30", res.Aviso);
        Assert.Empty(sefaz.Chamadas);
    }
}

public class MensagensTestes
{
    private static void ValidarXsd(string xml, string xsd)
    {
        var set = new XmlSchemaSet { XmlResolver = new XmlUrlResolver() };
        set.Add(Ns.Nfe, Path.Combine(Dados.Dir, "xsd", xsd));
        var erros = new List<string>();
        var doc = new XmlDocument();
        doc.LoadXml(xml);
        doc.Schemas = set;
        doc.Validate((_, e) => erros.Add(e.Message));
        Assert.Empty(erros);
    }

    [Fact]
    public void DistDFe_valida_no_xsd_oficial()
    {
        ValidarXsd(Mensagens.DistDFeNsu(1, 35, "11222333000181", "123"), "distDFeInt_v1.01.xsd");
        ValidarXsd(Mensagens.DistDFeChave(1, 35, "11222333000181", Dados.ChaveCancelada), "distDFeInt_v1.01.xsd");
    }

    [Fact]
    public void Evento_de_ciencia_valida_no_xsd_e_assinatura_confere()
    {
        using var cert = Dados.CertificadoTeste();
        var quando = new DateTimeOffset(2026, 12, 15, 8, 0, 0, TimeSpan.FromHours(-3));
        var eventos = new[] { Dados.ChaveExemplo, Dados.ChaveCancelada }
            .Select(c => Mensagens.EventoCiencia(1, "11222333000181", c, quando, cert)).ToList();
        var env = Mensagens.EnvEvento("261215080000123", eventos);
        ValidarXsd(env, "envConfRecebto_v1.00.xsd");

        // confere cada assinatura dentro do lote, como a SEFAZ faz
        var doc = new XmlDocument { PreserveWhitespace = true };
        doc.LoadXml(env);
        var nsm = new XmlNamespaceManager(doc.NameTable);
        nsm.AddNamespace("n", Ns.Nfe);
        nsm.AddNamespace("ds", SignedXml.XmlDsigNamespaceUrl);
        var evs = doc.SelectNodes("//n:evento", nsm)!;
        Assert.Equal(2, evs.Count);
        foreach (XmlElement ev in evs)
        {
            var isolado = new XmlDocument { PreserveWhitespace = true };
            isolado.AppendChild(isolado.ImportNode(ev, true));
            var sx = new SignedXml(isolado);
            sx.LoadXml((XmlElement)isolado.SelectSingleNode("//ds:Signature", nsm)!);
            Assert.True(sx.CheckSignature(cert, true));
            Assert.Equal(SignedXml.XmlDsigRSASHA1Url, sx.SignatureMethod);
        }
        Assert.Contains("<dhEvento>2026-12-15T08:00:00-03:00</dhEvento>", env);
        Assert.Contains("<cOrgao>91</cOrgao>", env);
    }

    [Fact]
    public void Le_retorno_da_distribuicao_com_docZip()
    {
        string Zip(string s)
        {
            using var ms = new MemoryStream();
            using (var gz = new GZipStream(ms, CompressionLevel.Optimal)) gz.Write(Encoding.UTF8.GetBytes(s));
            return Convert.ToBase64String(ms.ToArray());
        }
        var res = Dados.ResNFe(Dados.ChaveExemplo);
        var soap = Mensagens.EnvelopeSoap(
            "<nfeDistDFeInteresseResponse xmlns=\"http://www.portalfiscal.inf.br/nfe/wsdl/NFeDistribuicaoDFe\"><nfeDistDFeInteresseResult>" +
            $"<retDistDFeInt xmlns=\"{Ns.Nfe}\" versao=\"1.01\"><tpAmb>1</tpAmb><verAplic>1.7.6</verAplic><cStat>138</cStat>" +
            "<xMotivo>Documento localizado</xMotivo><dhResp>2026-12-15T08:00:00-03:00</dhResp><ultNSU>000000000000007</ultNSU><maxNSU>000000000000009</maxNSU>" +
            $"<loteDistDFeInt><docZip NSU=\"000000000000007\" schema=\"resNFe_v1.01.xsd\">{Zip(res)}</docZip></loteDistDFeInt>" +
            "</retDistDFeInt></nfeDistDFeInteresseResult></nfeDistDFeInteresseResponse>");
        var r = Mensagens.LerRetornoDistribuicao(soap);
        Assert.Equal(138, r.CStat);
        Assert.Equal("000000000000007", r.UltNsu);
        Assert.Equal("000000000000009", r.MaxNsu);
        Assert.Equal(res, Assert.Single(r.Documentos).Xml);
    }

    [Fact]
    public void Le_retorno_de_evento()
    {
        var soap = Mensagens.EnvelopeSoap(
            "<nfeRecepcaoEventoNFResult xmlns=\"http://www.portalfiscal.inf.br/nfe/wsdl/NFeRecepcaoEvento4\">" +
            $"<retEnvEvento xmlns=\"{Ns.Nfe}\" versao=\"1.00\"><idLote>1</idLote><tpAmb>1</tpAmb><verAplic>AN</verAplic><cOrgao>91</cOrgao>" +
            "<cStat>128</cStat><xMotivo>Lote de evento processado</xMotivo><retEvento versao=\"1.00\"><infEvento>" +
            $"<tpAmb>1</tpAmb><verAplic>AN</verAplic><cOrgao>91</cOrgao><cStat>135</cStat><xMotivo>Evento registrado e vinculado a NF-e</xMotivo><chNFe>{Dados.ChaveExemplo}</chNFe>" +
            "</infEvento></retEvento></retEnvEvento></nfeRecepcaoEventoNFResult>");
        var r = Assert.Single(Mensagens.LerRetornoEvento(soap));
        Assert.Equal(135, r.CStat);
        Assert.Equal(Dados.ChaveExemplo, r.Chave);
    }

    [Fact]
    public void Certificado_ecnpj_extrai_cnpj()
    {
        using var cert = Dados.CertificadoTeste();
        var info = Certificados.Descrever(cert);
        Assert.Equal("11222333000181", info.Cnpj);
        Assert.Equal("EMPRESA TESTE LTDA", info.Nome);
    }

    [Fact]
    public void Senha_protegida_volta_igual()
    {
        Assert.Equal("minha senha", Senhas.Revelar(Senhas.Proteger("minha senha")));
    }
}

public class DanfeTestes
{
    public static string Saida => Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "pdfs")).FullName;

    [Fact]
    public void Gera_pdf_de_uma_pagina()
    {
        var bytes = Danfe.GerarBytes(Dados.ProcNFe);
        Assert.True(bytes.Length > 1000);
        File.WriteAllBytes(Path.Combine(Saida, "danfe_exemplo.pdf"), bytes);
    }

    [Fact]
    public void Gera_pdf_com_muitos_itens_em_varias_paginas()
    {
        var xml = System.Xml.Linq.XDocument.Parse(Dados.ProcNFe);
        var x = System.Xml.Linq.XNamespace.Get(Ns.Nfe);
        var det = xml.Descendants(x + "det").First();
        for (int i = 2; i <= 70; i++)
        {
            var novo = new System.Xml.Linq.XElement(det);
            novo.SetAttributeValue("nItem", i);
            novo.Element(x + "prod")!.Element(x + "xProd")!.Value = $"PRODUTO DE TESTE NUMERO {i} COM DESCRICAO UM POUCO MAIS LONGA PARA QUEBRAR LINHA";
            xml.Descendants(x + "det").Last().AddAfterSelf(novo);
        }
        var bytes = Danfe.GerarBytes(xml.ToString());
        File.WriteAllBytes(Path.Combine(Saida, "danfe_muitos_itens.pdf"), bytes);
    }

    [Fact]
    public void Formata_nome_de_arquivo_sem_caracteres_invalidos()
    {
        Assert.Equal("2026-11-30 - NF 289877 - A B C LTDA", Formatar.NomeArquivo("2026-11-30 - NF 289877 - A/B:C  LTDA."));
    }
}
