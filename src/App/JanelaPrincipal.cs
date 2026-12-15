using System.Diagnostics;

namespace BaixaNotas;

/// <summary>Janela do dia a dia: um botão para buscar, um para abrir a pasta, e o que aconteceu.</summary>
public class JanelaPrincipal : Form
{
    private Configuracao _cfg;
    private readonly bool _auto;
    private CancellationTokenSource? _cts;
    private bool _rodando;

    private readonly Label _titulo = Estilo.Rotulo("", Estilo.Titulo);
    private readonly Label _status = Estilo.Rotulo("", Estilo.Grande);
    private readonly Label _detalhe = Estilo.Rotulo("", Estilo.Normal, Estilo.Cinza);
    private readonly ProgressBar _barra = new() { Style = ProgressBarStyle.Marquee, Height = 10, Dock = DockStyle.Top, Visible = false, MarqueeAnimationSpeed = 30 };
    private readonly Button _buscar = Estilo.Botao("Buscar notas agora", principal: true);
    private readonly Button _pasta = Estilo.Botao("Abrir pasta das notas");
    private readonly Button _config = Estilo.Botao("Configurações");
    private readonly ListBox _lista = new() { Dock = DockStyle.Fill, Font = Estilo.Normal, IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle, HorizontalScrollbar = true };
    private readonly System.Windows.Forms.Timer _timerFechar = new() { Interval = 1000 };
    private int _segundosParaFechar;

    public JanelaPrincipal(Configuracao cfg, bool auto)
    {
        _cfg = cfg;
        _auto = auto;

        Text = "Baixar Notas Fiscais";
        Font = Estilo.Normal;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(760, 540);
        MinimumSize = new Size(560, 420);
        BackColor = Color.White;
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);

        var botoes = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = new Padding(0, 12, 0, 12) };
        botoes.Controls.AddRange(new Control[] { _buscar, _pasta, _config });
        _pasta.Margin = _config.Margin = new Padding(0, 8, 10, 0);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(20, 16, 20, 16) };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(_titulo, 0, 0);
        layout.Controls.Add(_status, 0, 1);
        layout.Controls.Add(_detalhe, 0, 2);
        layout.Controls.Add(_barra, 0, 3);
        layout.Controls.Add(botoes, 0, 4);
        layout.Controls.Add(_lista, 0, 5);
        Controls.Add(layout);

        Resize += (_, _) => _detalhe.MaximumSize = _status.MaximumSize = new Size(Math.Max(200, ClientSize.Width - 50), 0);

        _buscar.Click += async (_, _) => { PararTimer(); await Buscar(); };
        _pasta.Click += (_, _) => { PararTimer(); AbrirPasta(); };
        _config.Click += (_, _) => { PararTimer(); AbrirConfiguracoes(); };
        _lista.MouseDown += (_, _) => PararTimer();
        _timerFechar.Tick += (_, _) => ContarParaFechar();
        FormClosing += AoFechar;
        Shown += async (_, _) => { if (_auto) await Buscar(); };

        AtualizarCabecalho();
    }

    private void AtualizarCabecalho()
    {
        _titulo.Text = string.IsNullOrWhiteSpace(_cfg.NomeEmpresa) ? "Notas fiscais" : $"Notas fiscais — {_cfg.NomeEmpresa}";
        var estado = Estado.Carregar();
        if (estado.UltimaBusca is { } quando)
        {
            _status.Text = $"Última busca: {Quando(quando)}";
            _detalhe.Text = estado.UltimoResultado ?? "";
        }
        else
        {
            _status.Text = "Nenhuma busca feita ainda.";
            _detalhe.Text = "Clique em \"Buscar notas agora\".";
        }
        _status.ForeColor = SystemColors.ControlText;
    }

    private static string Quando(DateTimeOffset d) =>
        d.Date == DateTime.Today ? $"hoje às {d:HH:mm}" : d.Date == DateTime.Today.AddDays(-1) ? $"ontem às {d:HH:mm}" : $"{d:dd/MM/yyyy} às {d:HH:mm}";

    private void Escrever(string msg) => this.NaTela(() =>
    {
        _lista.Items.Add($"{DateTime.Now:HH:mm}   {msg}");
        _lista.TopIndex = Math.Max(0, _lista.Items.Count - 1);
        _detalhe.Text = msg;
    });

    private async Task Buscar()
    {
        if (_rodando) return;
        _rodando = true;
        _cts = new CancellationTokenSource();
        _buscar.Enabled = _config.Enabled = false;
        _barra.Visible = true;
        _status.Text = "Buscando notas...";
        _status.ForeColor = SystemColors.ControlText;
        _lista.Items.Clear();

        var cfg = _cfg;
        var token = _cts.Token;
        Resumo? resumo = null;
        string? erro = null;
        try
        {
            resumo = await Task.Run(async () =>
            {
                await EsperarDrive(cfg, token);
                using var cert = Certificados.Carregar(cfg);
                if (cert.NotAfter < DateTime.Now)
                    throw new ErroAmigavel($"O certificado digital venceu em {cert.NotAfter:dd/MM/yyyy}. É preciso renovar e escolher o novo em Configurações.");
                using var sefaz = new SefazHttp(cfg, cert, Log.Escrever);
                var estado = Estado.Carregar();
                var r = await new Executor(cfg, estado, sefaz, Escrever).RodarAsync(token);
                estado.UltimaBusca = DateTimeOffset.Now;
                estado.UltimoResultado = r.NotasSalvas.Count == 0 ? "Nenhuma nota nova." : $"{r.NotasSalvas.Count} nota(s) nova(s) salva(s).";
                estado.Salvar();
                return r;
            }, token);
        }
        catch (OperationCanceledException) { erro = "Busca interrompida."; }
        catch (ErroAmigavel e) { erro = e.Message; }
        catch (ErroSefaz e) { erro = $"A SEFAZ recusou o pedido: {e.Message}"; }
        catch (Exception e) { erro = "Erro inesperado: " + e.Message; }
        if (erro != null) Log.Escrever("ERRO: " + erro);

        if (IsDisposed) return;
        _rodando = false;
        _barra.Visible = false;
        _buscar.Enabled = _config.Enabled = true;

        if (erro != null)
        {
            _status.Text = "Não foi possível buscar as notas";
            _status.ForeColor = Estilo.Vermelho;
            _detalhe.Text = erro;
            _lista.Items.Add("✖ " + erro.Replace("\n", " "));
            _lista.Items.Add($"Registro detalhado em: {Locais.PastaLogs}");
            return;
        }

        MostrarResumo(resumo!);
    }

    private void MostrarResumo(Resumo r)
    {
        _lista.Items.Add("");
        if (r.NotasSalvas.Count > 0)
        {
            _status.Text = $"✔ {r.NotasSalvas.Count} nota(s) nova(s) salva(s)";
            _status.ForeColor = Estilo.Verde;
            _lista.Items.Add("Notas salvas:");
            foreach (var n in r.NotasSalvas) _lista.Items.Add("   ✔ " + n);
        }
        else
        {
            _status.Text = "✔ Nenhuma nota nova";
            _status.ForeColor = Estilo.Verde;
        }
        foreach (var c in r.Canceladas) _lista.Items.Add("   ⚠ ATENÇÃO: " + c);
        foreach (var a in r.Avisos) _lista.Items.Add("   ⚠ " + a);

        _detalhe.Text = r.AindaPendentes > 0
            ? $"{r.AindaPendentes} nota(s) ainda aguardando a SEFAZ liberar. Elas virão na próxima busca."
            : $"As notas ficam em: {_cfg.PastaDestino}";
        if (r.Canceladas.Count > 0)
        {
            _status.Text += $" — {r.Canceladas.Count} cancelada(s)";
            _status.ForeColor = Estilo.Laranja;
        }

        // aberto sozinho na inicialização e sem nada de novo: fecha sozinho
        if (_auto && r.NotasSalvas.Count == 0 && r.Canceladas.Count == 0 && r.Avisos.Count == 0 && r.AindaPendentes == 0)
        {
            _segundosParaFechar = 30;
            _timerFechar.Start();
            ContarParaFechar();
        }
    }

    private void ContarParaFechar()
    {
        if (_segundosParaFechar <= 0) { _timerFechar.Stop(); Close(); return; }
        _detalhe.Text = $"Esta janela fecha sozinha em {_segundosParaFechar} s.";
        _segundosParaFechar--;
    }

    private void PararTimer()
    {
        if (!_timerFechar.Enabled) return;
        _timerFechar.Stop();
        _detalhe.Text = $"As notas ficam em: {_cfg.PastaDestino}";
    }

    /// <summary>Ao ligar o PC, o Google Drive demora um pouco para montar as unidades: espera até 3 minutos.</summary>
    private async Task EsperarDrive(Configuracao cfg, CancellationToken ct)
    {
        bool Pronto() =>
            (string.IsNullOrEmpty(cfg.CertificadoArquivo) || File.Exists(cfg.CertificadoArquivo)) &&
            Directory.Exists(Path.GetPathRoot(cfg.PastaDestino));
        if (Pronto()) return;
        Escrever("Aguardando o Google Drive ficar disponível...");
        for (int i = 0; i < 36 && !Pronto(); i++) await Task.Delay(5000, ct);
        if (!string.IsNullOrEmpty(cfg.CertificadoArquivo) && !File.Exists(cfg.CertificadoArquivo))
            throw new ErroAmigavel($"Não encontrei o arquivo do certificado:\n{cfg.CertificadoArquivo}\n\nConfira se o Google Drive está aberto e conectado.");
        if (!Directory.Exists(Path.GetPathRoot(cfg.PastaDestino)))
            throw new ErroAmigavel($"A pasta das notas não está disponível:\n{cfg.PastaDestino}\n\nConfira se o Google Drive está aberto e conectado.");
    }

    private void AbrirPasta()
    {
        try
        {
            Directory.CreateDirectory(_cfg.PastaDestino);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_cfg.PastaDestino}\"") { UseShellExecute = true });
        }
        catch (Exception e)
        {
            MessageBox.Show(this, "Não consegui abrir a pasta:\n" + e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void AbrirConfiguracoes()
    {
        using var j = new JanelaConfiguracao(_cfg);
        if (j.ShowDialog(this) == DialogResult.OK && j.Resultado != null)
        {
            _cfg = j.Resultado;
            AtualizarCabecalho();
        }
    }

    private void AoFechar(object? sender, FormClosingEventArgs e)
    {
        if (!_rodando || e.CloseReason != CloseReason.UserClosing) { _cts?.Cancel(); return; }
        var r = MessageBox.Show(this,
            "A busca ainda está em andamento (pode estar esperando a SEFAZ liberar as notas).\n\n" +
            "Se fechar agora, as notas que faltam virão na próxima vez. Fechar mesmo assim?",
            Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (r == DialogResult.No) e.Cancel = true;
        else _cts?.Cancel();
    }
}
