using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace BaixaNotas;

public enum TipoItem { Salva, PdfCompletado, XmlCompletado, Cancelada, Pendente }

/// <summary>Uma nota no resumo da busca, para a tela mostrar em lista.</summary>
public record ItemNota(TipoItem Tipo, string Numero, string Emitente, DateTimeOffset? Data, decimal? Valor);

/// <summary>Situação no meio da busca, quando o programa vai esperar a SEFAZ liberar notas.</summary>
public record Progresso(IReadOnlyList<ItemNota> Itens, IReadOnlyList<ItemNota> Pendentes, DateTimeOffset ProximaTentativa);

public class Resumo
{
    /// <summary>As notas desta busca (salvas, completadas, canceladas e pendentes).</summary>
    public List<ItemNota> Itens { get; } = new();
    public List<string> NotasSalvas { get; } = new();
    public List<string> Canceladas { get; } = new();
    public List<string> Avisos { get; } = new();
    public int AindaPendentes { get; set; }
}

/// <summary>
/// Fluxo diário:
/// 1. pergunta à SEFAZ (Distribuição DF-e) o que há de novo para o CNPJ, a partir do último NSU;
/// 2. notas completas (procNFe) → salva XML + PDF;
/// 3. notas só com resumo (resNFe) → registra "Ciência da Operação", que libera o XML completo;
/// 4. se ficaram notas aguardando, espera o intervalo exigido pela SEFAZ (1 hora) e tenta de novo.
/// </summary>
public class Executor(
    Configuracao cfg,
    Estado estado,
    ISefaz sefaz,
    Action<string> mostrar,
    Func<DateTimeOffset>? relogio = null,
    Func<TimeSpan, CancellationToken, Task>? esperar = null,
    Action<string, string>? gerarPdf = null,
    Action<Progresso>? progresso = null)
{
    private readonly Func<DateTimeOffset> _agora = relogio ?? (() => DateTimeOffset.Now);
    private readonly Func<TimeSpan, CancellationToken, Task> _esperar = esperar ?? Task.Delay;
    private readonly Action<string, string> _gerarPdf = gerarPdf ?? Danfe.GerarPdf;
    private readonly Resumo _resumo = new();
    private IndicePasta _indice = new();

    public static readonly TimeSpan IntervaloSefaz = TimeSpan.FromMinutes(61);

    public async Task<Resumo> RodarAsync(CancellationToken ct = default)
    {
        mostrar("Verificando as notas que já estão na pasta...");
        _indice = IndicePasta.Construir(cfg.PastaDestino, estado, _agora());
        if (_indice.Total > 0) mostrar($"{_indice.Completas} nota(s) já estão na pasta (XML e PDF).");
        CompletarParciais();
        foreach (var chave in estado.Pendentes.Keys.Where(_indice.Completa).ToList()) estado.Pendentes.Remove(chave);
        estado.Salvar();

        var usouSimulacao = AproveitarSimulacao();
        // por padrão não fica esperando a SEFAZ (o programa ficaria aberto por horas): faz uma passada e termina;
        // as notas que faltarem vêm na próxima vez que o programa for aberto
        var ciclos = cfg.EsperarLiberacao ? Math.Max(1, cfg.MaxCiclos) : 1;
        for (int ciclo = 1; ciclo <= ciclos; ciclo++)
        {
            // logo depois de uma simulação a SEFAZ ainda não deixa consultar: segue direto para a ciência
            var pularConsulta = ciclo == 1 && usouSimulacao && Proxima() > _agora();
            if (!pularConsulta && !cfg.EsperarLiberacao && Proxima() > _agora())
            {
                mostrar($"A SEFAZ só deixa consultar novidades de novo às {Proxima():HH:mm}. As notas novas vêm na próxima vez que abrir o programa.");
                pularConsulta = true;
            }
            if (!pularConsulta)
            {
                await AguardarLiberacao(ct);
                await BuscarNovidades(ct);
            }
            await Manifestar(ct);
            await BuscarPorChave(ct);

            var aguardando = estado.Pendentes.Values.Count(p => p.CienciaEm != null);
            if (aguardando == 0 || ciclo == ciclos) break;

            progresso?.Invoke(new Progresso(_resumo.Itens.ToList(), PendentesComoItens(p => p.CienciaEm != null), Proxima()));
            if (_resumo.NotasSalvas.Count > 0) mostrar($"{_resumo.NotasSalvas.Count} nota(s) salva(s) até agora.");
            mostrar($"Faltam {aguardando} nota(s), que a SEFAZ libera em até 1 hora:");
            foreach (var p in estado.Pendentes.Values.Where(p => p.CienciaEm != null).OrderBy(p => p.DataEmissao))
                mostrar($"   • {Rotulo(p)}" + (p.Valor is { } v ? $" — R$ {v.ToString("N2", new CultureInfo("pt-BR"))}" : ""));
            mostrar($"Vou buscar de novo às {Proxima():HH:mm}. Pode minimizar esta janela; se fechar, elas virão na próxima vez.");
        }
        _resumo.AindaPendentes = estado.Pendentes.Count;
        _resumo.Itens.AddRange(PendentesComoItens(_ => true));
        return _resumo;
    }

    private bool AproveitarSimulacao()
    {
        var docs = Simulacao.Documentos(cfg, estado);
        var ult = Simulacao.UltNsu(cfg, estado);
        if (ult == null) { Simulacao.Limpar(); return false; }
        if (docs.Count > 0) mostrar($"Aproveitando {docs.Count} documento(s) da simulação...");
        foreach (var d in docs) Processar(d);
        if (string.CompareOrdinal(ult, estado.UltNsu) > 0) estado.UltNsu = ult;
        estado.Salvar();
        Simulacao.Limpar();
        return true;
    }

    private DateTimeOffset Proxima() => estado.ProximaConsultaPermitida ?? _agora();

    private async Task AguardarLiberacao(CancellationToken ct)
    {
        var falta = Proxima() - _agora();
        if (falta <= TimeSpan.Zero) return;
        mostrar($"A SEFAZ só permite uma nova consulta às {Proxima():HH:mm}. Aguardando...");
        await _esperar(falta, ct);
    }

    private void Bloquear(string motivo)
    {
        estado.ProximaConsultaPermitida = _agora() + IntervaloSefaz;
        estado.Salvar();
        Log.Escrever(motivo);
    }

    private async Task BuscarNovidades(CancellationToken ct)
    {
        mostrar("Consultando a SEFAZ...");
        for (int pagina = 0; pagina < 200; pagina++)
        {
            var ret = await sefaz.ConsultarNsuAsync(estado.UltNsu, ct);
            Log.Escrever($"DistDFe ultNSU={estado.UltNsu}: {ret.CStat} {ret.Motivo} (ult={ret.UltNsu} max={ret.MaxNsu}, {ret.Documentos.Count} docs)");
            switch (ret.CStat)
            {
                case 137: // nenhum documento localizado
                    if (!string.IsNullOrEmpty(ret.UltNsu)) estado.UltNsu = ret.UltNsu;
                    Bloquear("Sem novidades; próxima consulta em 1 hora.");
                    return;
                case 138: // documentos localizados
                    foreach (var d in ret.Documentos.OrderBy(d => d.Nsu)) Processar(d);
                    estado.UltNsu = ret.UltNsu;
                    estado.Salvar();
                    if (string.CompareOrdinal(ret.UltNsu, ret.MaxNsu) >= 0)
                    {
                        Bloquear("Chegou ao fim da fila de documentos.");
                        return;
                    }
                    break;
                case 656: // consumo indevido
                    Bloquear("SEFAZ pediu para aguardar (656).");
                    _resumo.Avisos.Add("A SEFAZ pediu para esperar 1 hora antes de consultar de novo.");
                    return;
                default:
                    throw new ErroSefaz(ret.CStat, ret.Motivo);
            }
        }
    }

    private async Task Manifestar(CancellationToken ct)
    {
        var semCiencia = estado.Pendentes.Values.Where(p => p.CienciaEm == null).Select(p => p.Chave).ToList();
        if (semCiencia.Count == 0) return;
        mostrar($"Pedindo à SEFAZ a liberação de {semCiencia.Count} nota(s) nova(s)...");
        foreach (var lote in semCiencia.Chunk(20))
        {
            var rets = await sefaz.ManifestarCienciaAsync(lote, ct);
            foreach (var r in rets)
            {
                Log.Escrever($"Ciência {r.Chave}: {r.CStat} {r.Motivo}");
                if (!estado.Pendentes.TryGetValue(r.Chave, out var p)) continue;
                // 135/136 = registrado; 573 = já existia (duplicidade); 596 = já tem manifestação conclusiva
                if (r.CStat is 135 or 136 or 573 or 596)
                    p.CienciaEm = _agora();
                else
                    _resumo.Avisos.Add($"Não foi possível liberar a nota {Rotulo(p)}: {r.Motivo} ({r.CStat})");
            }
            estado.Salvar();
        }
    }

    /// <summary>Para notas com ciência há mais de 1 hora e que ainda não vieram na fila, pergunta pela chave (no máximo 20 por vez).</summary>
    private async Task BuscarPorChave(CancellationToken ct)
    {
        var agora = _agora();
        var alvo = estado.Pendentes.Values
            .Where(p => p.CienciaEm != null && agora - p.CienciaEm >= TimeSpan.FromHours(1)
                        && (p.UltimaConsultaPorChave == null || agora - p.UltimaConsultaPorChave >= TimeSpan.FromHours(6)))
            .Take(20).ToList();
        foreach (var p in alvo)
        {
            var ret = await sefaz.ConsultarChaveAsync(p.Chave, ct);
            Log.Escrever($"consChNFe {p.Chave}: {ret.CStat} {ret.Motivo}");
            p.UltimaConsultaPorChave = _agora();
            if (ret.CStat == 656) { Bloquear("SEFAZ pediu para aguardar (656) na consulta por chave."); break; }
            if (ret.CStat == 138) foreach (var d in ret.Documentos) Processar(d);
            estado.Salvar();
        }
    }

    // ---------- tratamento de cada documento ----------

    public void Processar(DocumentoDistribuido d)
    {
        try
        {
            var xml = XDocument.Parse(d.Xml);
            if (d.Schema.StartsWith("procNFe")) SalvarNota(d.Xml, xml);
            else if (d.Schema.StartsWith("resNFe")) RegistrarResumo(xml);
            else if (d.Schema.StartsWith("procEventoNFe") || d.Schema.StartsWith("resEvento")) TratarEvento(d, xml);
            else Log.Escrever($"Documento ignorado: NSU {d.Nsu} schema {d.Schema}");
        }
        catch (Exception e)
        {
            // guarda o documento bruto para não perder nada
            var dir = Directory.CreateDirectory(Path.Combine(Locais.Home, "nao-processados")).FullName;
            File.WriteAllText(Path.Combine(dir, $"{d.Nsu}-{d.Schema}.xml"), d.Xml, new UTF8Encoding(false));
            Log.Escrever($"Erro processando NSU {d.Nsu}: {e}");
            _resumo.Avisos.Add($"Um documento (NSU {d.Nsu}) não pôde ser processado; foi guardado em {dir}.");
        }
    }

    private void RegistrarResumo(XDocument xml)
    {
        var r = xml.Root!;
        var chave = (string?)r.Element(Ns.X + "chNFe") ?? "";
        if (chave.Length != 44 || estado.Baixadas.ContainsKey(chave) || _indice.Completa(chave)) return;
        var situacao = (string?)r.Element(Ns.X + "cSitNFe");
        var emitente = (string?)r.Element(Ns.X + "xNome") ?? "";
        if (situacao is "2" or "3")
        {
            _resumo.Canceladas.Add($"NF {NumeroDaChave(chave)} de {emitente} ({(situacao == "3" ? "cancelada" : "denegada")})");
            _resumo.Itens.Add(new ItemNota(TipoItem.Cancelada, NumeroDaChave(chave), emitente, Data((string?)r.Element(Ns.X + "dhEmi")), Decimal((string?)r.Element(Ns.X + "vNF"))));
            estado.Pendentes.Remove(chave);
            return;
        }
        if (estado.Pendentes.ContainsKey(chave)) return;
        estado.Pendentes[chave] = new Pendente
        {
            Chave = chave,
            Emitente = emitente,
            NumeroNota = NumeroDaChave(chave),
            DataEmissao = (string?)r.Element(Ns.X + "dhEmi"),
            Valor = decimal.TryParse((string?)r.Element(Ns.X + "vNF"), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : null,
            VistaEm = _agora(),
        };
    }

    private void SalvarNota(string xmlTexto, XDocument xml)
    {
        var inf = xml.Descendants(Ns.X + "infNFe").First();
        var chave = ((string?)inf.Attribute("Id") ?? "").Replace("NFe", "");
        var ide = inf.Element(Ns.X + "ide")!;
        var emit = inf.Element(Ns.X + "emit")!;
        var numero = (string?)ide.Element(Ns.X + "nNF") ?? NumeroDaChave(chave);
        var emitente = (string?)emit.Element(Ns.X + "xNome") ?? "Fornecedor";
        var dhEmi = DateTimeOffset.Parse((string?)ide.Element(Ns.X + "dhEmi") ?? (string?)ide.Element(Ns.X + "dEmi") ?? _agora().ToString("o"), CultureInfo.InvariantCulture);

        var pasta = PastasDoMes.Localizar(cfg.PastaDestino, dhEmi);
        var baseNome = Path.Combine(pasta, Formatar.NomeArquivo($"{dhEmi:yyyy-MM-dd} - NF {numero} - {emitente}"));

        var rotulo = $"NF {numero} — {emitente} — {dhEmi:dd/MM/yyyy}";
        var valor = Decimal(inf.Element(Ns.X + "total")?.Element(Ns.X + "ICMSTot")?.Element(Ns.X + "vNF")?.Value);
        void Item(TipoItem t) => _resumo.Itens.Add(new ItemNota(t, numero, emitente, dhEmi, valor));
        var existente = _indice.Obter(chave);
        if (existente?.Completa == true)
        {
            baseNome = Path.ChangeExtension(existente.Xml!, null)!; // já está na pasta: não baixa de novo
        }
        else if (existente?.Xml != null)
        {
            baseNome = Path.ChangeExtension(existente.Xml, null)!;  // só tem o XML: gera o PDF ao lado
            if (GerarPdf(xmlTexto, baseNome + ".pdf", numero)) { _resumo.NotasSalvas.Add(rotulo + " (PDF que faltava)"); Item(TipoItem.PdfCompletado); }
        }
        else if (existente?.Pdf != null)
        {
            baseNome = Path.ChangeExtension(existente.Pdf, null)!;  // só tem o PDF: salva o XML ao lado
            File.WriteAllText(baseNome + ".xml", xmlTexto, new UTF8Encoding(false));
            _indice.Registrar(chave, xml: baseNome + ".xml");
            _resumo.NotasSalvas.Add(rotulo + " (XML que faltava)");
            Item(TipoItem.XmlCompletado);
        }
        else
        {
            Directory.CreateDirectory(pasta);
            File.WriteAllText(baseNome + ".xml", xmlTexto, new UTF8Encoding(false));
            _indice.Registrar(chave, xml: baseNome + ".xml");
            GerarPdf(xmlTexto, baseNome + ".pdf", numero);
            _resumo.NotasSalvas.Add(rotulo);
            Item(TipoItem.Salva);
        }
        if (_indice.Obter(chave)?.Pdf == null && File.Exists(baseNome + ".pdf")) _indice.Registrar(chave, pdf: baseNome + ".pdf");
        estado.Baixadas[chave] = baseNome;
        estado.Pendentes.Remove(chave);
    }

    private void TratarEvento(DocumentoDistribuido d, XDocument xml)
    {
        var tp = xml.Descendants(Ns.X + "tpEvento").FirstOrDefault()?.Value;
        if (tp is not ("110111" or "110112")) return; // só cancelamentos interessam
        var chave = xml.Descendants(Ns.X + "chNFe").FirstOrDefault()?.Value ?? "";
        var nome = estado.Pendentes.TryGetValue(chave, out var p) ? Rotulo(p) : $"NF {NumeroDaChave(chave)}";
        _resumo.Itens.Add(new ItemNota(TipoItem.Cancelada, NumeroDaChave(chave), p?.Emitente ?? "", Data(p?.DataEmissao), p?.Valor));
        estado.Pendentes.Remove(chave);
        var naPasta = _indice.Obter(chave);
        string? baseNome = naPasta?.Xml ?? naPasta?.Pdf;
        if (baseNome != null) baseNome = Path.ChangeExtension(baseNome, null);
        else if (estado.Baixadas.TryGetValue(chave, out var b)) baseNome = b;
        if (baseNome != null && Directory.Exists(Path.GetDirectoryName(baseNome)))
        {
            File.WriteAllText(baseNome + " - CANCELAMENTO.xml", d.Xml, new UTF8Encoding(false));
            nome = Path.GetFileName(baseNome);
        }
        _resumo.Canceladas.Add($"{nome} foi CANCELADA pelo fornecedor");
    }

    private bool GerarPdf(string xmlTexto, string caminho, string numero)
    {
        try
        {
            _gerarPdf(xmlTexto, caminho);
            return true;
        }
        catch (Exception e)
        {
            Log.Escrever($"Erro gerando PDF {caminho}: {e}");
            _resumo.Avisos.Add($"O XML da NF {numero} foi salvo, mas o PDF não pôde ser gerado.");
            return false;
        }
    }

    /// <summary>Notas na pasta com só o XML (sem PDF): gera o PDF ao lado, sem precisar da SEFAZ.</summary>
    private void CompletarParciais()
    {
        // no máximo 10 por vez, para não ocupar o computador: as outras ficam para a próxima
        foreach (var (chave, arq) in _indice.Todas().Where(x => x.Arquivos.Xml != null && x.Arquivos.Pdf == null).Take(10).ToList())
        {
            try
            {
                var texto = File.ReadAllText(arq.Xml!);
                if (!texto.Contains("<nfeProc", StringComparison.Ordinal)) continue; // XML sem protocolo: não dá para gerar DANFE confiável
                var pdf = Path.ChangeExtension(arq.Xml!, ".pdf");
                if (GerarPdf(texto, pdf, NumeroDaChave(chave)))
                {
                    _indice.Registrar(chave, pdf: pdf);
                    _resumo.NotasSalvas.Add($"NF {NumeroDaChave(chave)} — {Path.GetFileName(pdf)} (PDF que faltava)");
                    try
                    {
                        var l = new LeitorNFe(XDocument.Parse(texto));
                        _resumo.Itens.Add(new ItemNota(TipoItem.PdfCompletado, l.Ide("nNF"), l.Emit("xNome"), Data(l.Ide("dhEmi")),
                            Decimal(XDocument.Parse(texto).Descendants(Ns.X + "vNF").FirstOrDefault()?.Value)));
                    }
                    catch { _resumo.Itens.Add(new ItemNota(TipoItem.PdfCompletado, NumeroDaChave(chave), Path.GetFileNameWithoutExtension(pdf), null, null)); }
                }
            }
            catch (Exception e) { Log.Escrever($"Não consegui completar {arq.Xml}: {e.Message}"); }
        }
    }

    private List<ItemNota> PendentesComoItens(Func<Pendente, bool> filtro) =>
        estado.Pendentes.Values.Where(filtro).OrderBy(p => p.DataEmissao)
            .Select(p => new ItemNota(TipoItem.Pendente, p.NumeroNota ?? "?", p.Emitente, Data(p.DataEmissao), p.Valor)).ToList();

    private static DateTimeOffset? Data(string? iso) =>
        DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    private static decimal? Decimal(string? v) =>
        decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : null;

    private static string Rotulo(Pendente p) => $"NF {p.NumeroNota} de {p.Emitente}";
    private static string NumeroDaChave(string chave) => chave.Length == 44 ? int.Parse(chave.Substring(25, 9)).ToString() : "?";
}

public static class Formatar
{
    private static readonly string[] Meses =
        { "Janeiro", "Fevereiro", "Março", "Abril", "Maio", "Junho", "Julho", "Agosto", "Setembro", "Outubro", "Novembro", "Dezembro" };

    public static string NomeMes(int mes) => Meses[mes - 1];

    public static string NomeArquivo(string s)
    {
        var invalidos = new HashSet<char>("<>:\"/\\|?*".Concat(Enumerable.Range(0, 32).Select(i => (char)i)));
        var limpo = new string(s.Select(c => invalidos.Contains(c) ? ' ' : c).ToArray());
        limpo = System.Text.RegularExpressions.Regex.Replace(limpo, @"\s+", " ").Trim().TrimEnd('.');
        return limpo.Length > 120 ? limpo[..120].Trim() : limpo;
    }

    public static string Cnpj(string c) =>
        c.Length == 14 ? $"{c[..2]}.{c[2..5]}.{c[5..8]}/{c[8..12]}-{c[12..]}" :
        c.Length == 11 ? $"{c[..3]}.{c[3..6]}.{c[6..9]}-{c[9..]}" : c;
}

public static class Log
{
    public static void Escrever(string msg)
    {
        try
        {
            File.AppendAllText(Path.Combine(Locais.PastaLogs, $"{DateTime.Now:yyyy-MM-dd}.txt"),
                $"{DateTime.Now:HH:mm:ss} {msg}{Environment.NewLine}");
        }
        catch { /* log nunca derruba o programa */ }
    }
}
