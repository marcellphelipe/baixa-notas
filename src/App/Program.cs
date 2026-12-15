namespace BaixaNotas;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.ThreadException += (_, e) => Falha(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Falha(e.ExceptionObject as Exception);

        using var mutex = new Mutex(true, "BaixaNotas-unico", out var primeiro);
        if (!primeiro)
        {
            MessageBox.Show("O programa já está aberto.", "Baixar Notas Fiscais", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var cfg = Configuracao.Carregar();
        var auto = args.Contains("--auto");
        if (cfg == null || args.Contains("--configurar"))
        {
            if (auto) return; // na inicialização do Windows, sem configuração, não incomoda
            using var janela = new JanelaConfiguracao(cfg);
            if (janela.ShowDialog() != DialogResult.OK || janela.Resultado == null) return;
            cfg = janela.Resultado;
            auto = false;
        }
        else if (!Instalacao.RodandoDaInstalacao && File.Exists(Instalacao.ExeInstalado))
        {
            // versão nova baixada e aberta: atualiza a cópia instalada
            try
            {
                Instalacao.Instalar(cfg.IniciarComWindows);
                MessageBox.Show("O programa foi atualizado. O arquivo baixado pode ser apagado.", "Baixar Notas Fiscais",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception e) { Log.Escrever("Falha ao atualizar: " + e); }
        }
        Application.Run(new JanelaPrincipal(cfg, auto));
    }

    private static void Falha(Exception? e)
    {
        Log.Escrever("ERRO INESPERADO: " + e);
        MessageBox.Show("Aconteceu um erro inesperado.\n\n" + e?.Message + "\n\nO detalhe ficou registrado em:\n" + Locais.PastaLogs,
            "Baixar Notas Fiscais", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}

/// <summary>Estilo comum das janelas.</summary>
internal static class Estilo
{
    public static readonly Font Normal = new("Segoe UI", 10.5f);
    public static readonly Font Titulo = new("Segoe UI Semibold", 15f);
    public static readonly Font Grande = new("Segoe UI Semibold", 12.5f);
    public static readonly Font Pequena = new("Segoe UI", 9f);
    public static readonly Color Verde = Color.FromArgb(22, 128, 61);
    public static readonly Color Vermelho = Color.FromArgb(185, 28, 28);
    public static readonly Color Laranja = Color.FromArgb(180, 83, 9);
    public static readonly Color Cinza = Color.FromArgb(90, 90, 90);
    public static readonly Color Azul = Color.FromArgb(29, 78, 216);

    public static Button Botao(string texto, bool principal = false)
    {
        var b = new Button
        {
            Text = texto,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = principal ? new Padding(18, 8, 18, 8) : new Padding(10, 4, 10, 4),
            Margin = new Padding(0, 0, 10, 0),
            Font = principal ? Grande : Normal,
            UseVisualStyleBackColor = !principal,
        };
        if (principal)
        {
            b.BackColor = Azul;
            b.ForeColor = Color.White;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
        }
        return b;
    }

    public static Label Rotulo(string texto, Font? fonte = null, Color? cor = null) => new()
    {
        Text = texto,
        AutoSize = true,
        Font = fonte ?? Normal,
        ForeColor = cor ?? SystemColors.ControlText,
        Margin = new Padding(0, 4, 0, 4),
    };

    /// <summary>Executa uma ação no thread da janela, mesmo se chamada de outro thread.</summary>
    public static void NaTela(this Control c, Action a)
    {
        if (c.IsDisposed) return;
        if (c.InvokeRequired) c.BeginInvoke(a); else a();
    }
}
