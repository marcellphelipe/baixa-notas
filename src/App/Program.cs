using Avalonia;
using Avalonia.Media;

namespace BaixaNotas;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Escrever("ERRO INESPERADO: " + e.ExceptionObject);

        if (OperatingSystem.IsWindows())
        {
            // versões antigas abriam sozinhas quando o computador ligava: desfaz isso
            try { Instalacao.IniciarComWindows(false); } catch (Exception e) { Log.Escrever("Não consegui remover a inicialização automática: " + e.Message); }
            // aberto pela inicialização automática antiga: não abre nada, só sai
            if (args.Contains("--auto")) return 0;
        }
        Economia.PrioridadeBaixa();

        using var mutex = new Mutex(true, "BaixaNotas-unico", out var primeiro);
        App.Argumentos = args;
        App.JaAberto = !primeiro;
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .With(new FontManagerOptions { DefaultFamilyName = "fonts:Inter#Inter" })
            .LogToTrace();
}
