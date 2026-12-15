using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace BaixaNotas;

/// <summary>Uma linha da lista de notas.</summary>
public class LinhaNota
{
    private static readonly CultureInfo Br = new("pt-BR");

    public required Geometry Icone { get; init; }
    public required IBrush Cor { get; init; }
    public required IBrush Fundo { get; init; }
    public required string Titulo { get; init; }
    public required string Subtitulo { get; init; }
    public required string Situacao { get; init; }
    public string Valor { get; init; } = "";
    public Thickness Separador { get; set; }

    public static LinhaNota De(ItemNota i)
    {
        var (icone, cor, fundo, situacao) = i.Tipo switch
        {
            TipoItem.Salva => (Icones.Check, Cores.Verde, Cores.VerdeClaro, "Salva"),
            TipoItem.PdfCompletado => (Icones.Documento, Cores.Verde, Cores.VerdeClaro, "PDF gerado"),
            TipoItem.XmlCompletado => (Icones.Documento, Cores.Verde, Cores.VerdeClaro, "XML salvo"),
            TipoItem.Cancelada => (Icones.Alerta, Cores.Vermelho, Cores.VermelhoClaro, "Cancelada"),
            _ => (Icones.Relogio, Cores.Ambar, Cores.AmbarClaro, "Aguardando SEFAZ"),
        };
        var emitente = string.IsNullOrWhiteSpace(i.Emitente) ? "Fornecedor" : i.Emitente;
        return new LinhaNota
        {
            Icone = icone, Cor = cor, Fundo = fundo, Situacao = situacao,
            Titulo = emitente,
            Subtitulo = $"NF {i.Numero}" + (i.Data is { } d ? $"  ·  {d:dd/MM/yyyy}" : ""),
            Valor = i.Valor is { } v ? v.ToString("C2", Br) : "",
        };
    }
}

public partial class JanelaPrincipal : Window
{
    private Configuracao _cfg;
    private readonly bool _auto;
    private CancellationTokenSource? _cts;
    private bool _rodando;
    private bool _fecharMesmo;
    private readonly ObservableCollection<LinhaNota> _notas = new();
    private readonly DispatcherTimer _timerFechar = new() { Interval = TimeSpan.FromSeconds(1) };
    private int _segundos;
    private string _detalheFinal = "";

    public JanelaPrincipal() : this(new Configuracao(), false) { }

    public JanelaPrincipal(Configuracao cfg, bool auto)
    {
        InitializeComponent();
        _cfg = cfg;
        _auto = auto;
        ListaNotas.ItemsSource = _notas;

        BotaoBuscar.Click += async (_, _) => { PararTimer(); await Buscar(); };
        BotaoPasta.Click += (_, _) => { PararTimer(); AbrirPasta(); };
        BotaoConfig.Click += async (_, _) => { PararTimer(); await AbrirConfiguracoes(); };
        PointerPressed += (_, _) => PararTimer();
        _timerFechar.Tick += (_, _) => ContarParaFechar();
        Closing += AoFechar;
        Opened += async (_, _) => { if (_auto) await Buscar(); };

        MostrarInicial();
    }

    // ---------- estados da tela (públicos para gerar as imagens de demonstração) ----------

    private void Status(Geometry icone, IBrush cor, IBrush fundo, string titulo, string detalhe, bool progresso)
    {
        StatusCirculo.Background = fundo;
        StatusIcone.Content = Icones.Criar(icone, cor, 28, 2.2);
        StatusTitulo.Text = titulo;
        StatusDetalhe.Text = detalhe;
        Progresso.IsVisible = false; // barra animada redesenha a tela o tempo todo: gasta processador à toa
        BotaoBuscar.IsEnabled = !progresso;
        BotaoConfig.IsEnabled = !progresso;
    }

    public void MostrarInicial()
    {
        Empresa.Text = string.IsNullOrWhiteSpace(_cfg.NomeEmpresa) ? "Configure o certificado da empresa" : $"{_cfg.NomeEmpresa}  ·  CNPJ {Formatar.Cnpj(_cfg.Cnpj)}";
        var estado = Estado.Carregar();
        if (estado.UltimaBusca is { } quando)
            Status(Icones.Check, Cores.Verde, Cores.VerdeClaro, "Tudo pronto",
                $"Última busca {Quando(quando)}. {estado.UltimoResultado}", false);
        else
            Status(Icones.Baixar, Cores.Destaque, Cores.DestaqueClaro, "Pronto para buscar as notas",
                "Clique em \"Buscar notas agora\". O programa consulta a SEFAZ e salva o XML e o PDF de cada nota na pasta.", false);
    }

    public void MostrarBuscando(string mensagem) =>
        Status(Icones.Atualizar, Cores.Destaque, Cores.DestaqueClaro, "Buscando notas…", mensagem, true);

    public void MostrarAguardando(Progresso p)
    {
        var salvas = p.Itens.Count(i => i.Tipo != TipoItem.Cancelada);
        Status(Icones.Relogio, Cores.Ambar, Cores.AmbarClaro,
            $"Aguardando a SEFAZ liberar {p.Pendentes.Count} nota(s)",
            (salvas > 0 ? $"{salvas} nota(s) já salva(s). " : "") +
            $"A SEFAZ só deixa buscar de novo às {p.ProximaTentativa:HH:mm}. Se fechar o programa, as notas que faltam vêm na próxima vez que abrir.",
            true);
        PreencherLista("Nesta busca", p.Itens.Concat(p.Pendentes));
    }

    public void MostrarConcluido(Resumo r)
    {
        var novas = r.Itens.Count(i => i.Tipo is TipoItem.Salva or TipoItem.XmlCompletado or TipoItem.PdfCompletado);
        var canceladas = r.Itens.Count(i => i.Tipo == TipoItem.Cancelada);
        var pendentes = r.Itens.Count(i => i.Tipo == TipoItem.Pendente);

        if (canceladas > 0)
            Status(Icones.Alerta, Cores.Ambar, Cores.AmbarClaro,
                novas > 0 ? $"{novas} nota(s) salva(s) · {canceladas} cancelada(s)" : $"{canceladas} nota(s) cancelada(s) pelo fornecedor",
                "Confira as notas marcadas como canceladas na lista abaixo.", false);
        else if (novas > 0)
            Status(Icones.Check, Cores.Verde, Cores.VerdeClaro, $"{novas} nota(s) nova(s) salva(s)",
                $"O XML e o PDF de cada nota estão na pasta do mês, em {_cfg.PastaDestino}.", false);
        else
            Status(Icones.Check, Cores.Verde, Cores.VerdeClaro, "Tudo em dia", "Nenhuma nota nova desde a última busca.", false);

        if (pendentes > 0)
            StatusDetalhe.Text += $" {pendentes} nota(s) ainda aguardando a SEFAZ: elas vêm na próxima busca.";
        foreach (var a in r.Avisos) StatusDetalhe.Text += "\n⚠ " + a;
        _detalheFinal = StatusDetalhe.Text ?? "";

        if (r.Itens.Count > 0) PreencherLista("Nesta busca", r.Itens);
        else SecaoNotas.IsVisible = false;

        // aberto sozinho ao ligar o computador e sem nada de novo: fecha sozinho
        if (_auto && novas == 0 && canceladas == 0 && pendentes == 0 && r.Avisos.Count == 0)
        {
            _segundos = 30;
            _timerFechar.Start();
            ContarParaFechar();
        }
    }

    public void MostrarErro(string mensagem)
    {
        Status(Icones.Erro, Cores.Vermelho, Cores.VermelhoClaro, "Não foi possível buscar as notas", mensagem, false);
        Detalhes.IsExpanded = true;
    }

    public void Escrever(string msg)
    {
        TextoDetalhes.Text += $"{DateTime.Now:HH:mm:ss}  {msg}\n";
        if (_rodando && StatusTitulo.Text?.StartsWith("Buscando") == true) StatusDetalhe.Text = msg;
    }

    private void PreencherLista(string titulo, IEnumerable<ItemNota> itens)
    {
        _notas.Clear();
        var ordem = itens.OrderBy(i => i.Tipo switch { TipoItem.Cancelada => 0, TipoItem.Pendente => 1, _ => 2 }).ThenByDescending(i => i.Data);
        foreach (var i in ordem)
        {
            var l = LinhaNota.De(i);
            l.Separador = _notas.Count == 0 ? new Thickness(0) : new Thickness(0, 1, 0, 0);
            _notas.Add(l);
        }
        TituloNotas.Text = titulo;
        ContagemNotas.Text = $"{_notas.Count} nota(s)";
        SecaoNotas.IsVisible = _notas.Count > 0;
    }

    private static string Quando(DateTimeOffset d) =>
        d.Date == DateTime.Today ? $"hoje às {d:HH:mm}" : d.Date == DateTime.Today.AddDays(-1) ? $"ontem às {d:HH:mm}" : $"em {d:dd/MM/yyyy} às {d:HH:mm}";

    // ---------- ações ----------

    private async Task Buscar()
    {
        if (_rodando) return;
        _rodando = true;
        _cts = new CancellationTokenSource();
        _notas.Clear();
        SecaoNotas.IsVisible = false;
        TextoDetalhes.Text = "";
        MostrarBuscando("Preparando…");

        var cfg = _cfg;
        var token = _cts.Token;
        void Msg(string m) => Dispatcher.UIThread.Post(() => Escrever(m));
        void Prog(Progresso p) => Dispatcher.UIThread.Post(() => MostrarAguardando(p));

        Resumo? resumo = null;
        string? erro = null;
        try
        {
            resumo = await Task.Run(async () =>
            {
                await EsperarDrive(cfg, Msg, token);
                using var cert = Certificados.Carregar(cfg);
                if (cert.NotAfter < DateTime.Now)
                    throw new ErroAmigavel($"O certificado digital venceu em {cert.NotAfter:dd/MM/yyyy}. É preciso renovar e escolher o novo em Configurações.");
                using var sefaz = new SefazHttp(cfg, cert, Log.Escrever);
                var estado = Estado.Carregar();
                var r = await new Executor(cfg, estado, sefaz, Msg, progresso: Prog).RodarAsync(token);
                var novas = r.Itens.Count(i => i.Tipo != TipoItem.Cancelada && i.Tipo != TipoItem.Pendente);
                estado.UltimaBusca = DateTimeOffset.Now;
                estado.UltimoResultado = novas == 0 ? "Nenhuma nota nova." : $"{novas} nota(s) nova(s) salva(s).";
                estado.Salvar();
                return r;
            }, token);
        }
        catch (OperationCanceledException) { erro = "Busca interrompida."; }
        catch (ErroAmigavel e) { erro = e.Message; }
        catch (ErroSefaz e) { erro = $"A SEFAZ recusou o pedido: {e.Message}"; }
        catch (Exception e) { erro = "Erro inesperado: " + e.Message; Log.Escrever("ERRO: " + e); }

        _rodando = false;
        Economia.LiberarMemoria();
        if (_fecharMesmo) return;
        if (erro != null)
        {
            Log.Escrever("ERRO: " + erro);
            Escrever("Registro detalhado em: " + Locais.PastaLogs);
            MostrarErro(erro);
        }
        else MostrarConcluido(resumo!);
    }

    /// <summary>Ao ligar o PC, o Google Drive demora para montar as unidades: espera até 3 minutos.</summary>
    private static async Task EsperarDrive(Configuracao cfg, Action<string> msg, CancellationToken ct)
    {
        bool Pronto() =>
            (string.IsNullOrEmpty(cfg.CertificadoArquivo) || File.Exists(cfg.CertificadoArquivo)) &&
            Directory.Exists(Path.GetPathRoot(cfg.PastaDestino));
        if (Pronto()) return;
        msg("Aguardando o Google Drive ficar disponível…");
        for (int i = 0; i < 36 && !Pronto(); i++) await Task.Delay(5000, ct);
        if (!string.IsNullOrEmpty(cfg.CertificadoArquivo) && !File.Exists(cfg.CertificadoArquivo))
            throw new ErroAmigavel($"Não encontrei o arquivo do certificado ({cfg.CertificadoArquivo}). Confira se o Google Drive está aberto e conectado.");
        if (!Directory.Exists(Path.GetPathRoot(cfg.PastaDestino)))
            throw new ErroAmigavel($"A pasta das notas não está disponível ({cfg.PastaDestino}). Confira se o Google Drive está aberto e conectado.");
    }

    private void ContarParaFechar()
    {
        if (_segundos <= 0) { _timerFechar.Stop(); Close(); return; }
        StatusDetalhe.Text = $"Nenhuma nota nova. Esta janela fecha sozinha em {_segundos} s.";
        _segundos--;
    }

    private void PararTimer()
    {
        if (!_timerFechar.IsEnabled) return;
        _timerFechar.Stop();
        StatusDetalhe.Text = _detalheFinal;
    }

    private void AbrirPasta()
    {
        try
        {
            Directory.CreateDirectory(_cfg.PastaDestino);
            if (OperatingSystem.IsWindows())
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_cfg.PastaDestino}\"") { UseShellExecute = true });
            else
            {
                var psi = new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open");
                psi.ArgumentList.Add(_cfg.PastaDestino);
                Process.Start(psi);
            }
        }
        catch (Exception e)
        {
            _ = Dialogo.Mostrar(this, "Não consegui abrir a pasta", e.Message, TipoDialogo.Aviso);
        }
    }

    private async Task AbrirConfiguracoes()
    {
        var j = new JanelaConfiguracao(_cfg);
        Configuracao? novo = null;
        j.Salvou += c => novo = c;
        await j.ShowDialog(this);
        if (novo != null)
        {
            _cfg = novo;
            MostrarInicial();
        }
    }

    private async void AoFechar(object? sender, WindowClosingEventArgs e)
    {
        if (!_rodando || _fecharMesmo) { _cts?.Cancel(); return; }
        e.Cancel = true;
        var sim = await Dialogo.Mostrar(this, "Fechar durante a busca?",
            "A busca ainda está em andamento (pode estar esperando a SEFAZ liberar notas). Se fechar agora, as notas que faltam vêm na próxima vez.",
            TipoDialogo.Pergunta, "Fechar", "Continuar aberto");
        if (!sim) return;
        _fecharMesmo = true;
        _cts?.Cancel();
        Close();
    }
}
