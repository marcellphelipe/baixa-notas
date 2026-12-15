using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace BaixaNotas;

public partial class App : Application
{
    public static string[] Argumentos { get; set; } = Array.Empty<string>();
    public static bool JaAberto { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnLastWindowClose;
            desktop.MainWindow = JanelaInicial(desktop);
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static Window JanelaInicial(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (JaAberto)
            return Dialogo.Janela("O programa já está aberto", "Procure a janela \"Baixar Notas Fiscais\" na barra de tarefas.", TipoDialogo.Info);

        var cfg = Configuracao.Carregar();
        var auto = Argumentos.Contains("--auto");

        if (cfg == null || Argumentos.Contains("--configurar"))
        {
            if (auto && cfg == null) { desktop.Shutdown(); return new Window(); }
            var config = new JanelaConfiguracao(cfg);
            config.Salvou += novo =>
            {
                var principal = new JanelaPrincipal(novo, auto: false);
                desktop.MainWindow = principal;
                principal.Show();
            };
            return config;
        }

        string? atualizado = null;
        if (!Instalacao.RodandoDaInstalacao && File.Exists(Instalacao.ExeInstalado))
        {
            // versão nova baixada e aberta: atualiza a cópia instalada
            try
            {
                Instalacao.Instalar(cfg.IniciarComWindows);
                atualizado = "O programa foi atualizado. O arquivo baixado pode ser apagado.";
            }
            catch (Exception e) { Log.Escrever("Falha ao atualizar: " + e); }
        }
        var janela = new JanelaPrincipal(cfg, auto);
        if (atualizado != null) janela.Opened += async (_, _) => await Dialogo.Mostrar(janela, "Atualizado", atualizado, TipoDialogo.Sucesso);
        return janela;
    }
}
