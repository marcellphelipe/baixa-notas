using Avalonia;
using Avalonia.Media;

namespace BaixaNotas;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Escrever("ERRO INESPERADO: " + e.ExceptionObject);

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
