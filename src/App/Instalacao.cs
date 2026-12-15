using Microsoft.Win32;

namespace BaixaNotas;

/// <summary>O próprio .exe se instala: copia para %LOCALAPPDATA%\BaixaNotas, cria atalho e liga a inicialização com o Windows.</summary>
public static class Instalacao
{
    public const string NomeAtalho = "Baixar Notas Fiscais";
    private const string ChaveRun = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValorRun = "BaixaNotas";

    public static string ExeInstalado => Path.Combine(Locais.Home, "BaixaNotas.exe");

    public static bool RodandoDaInstalacao =>
        string.Equals(Path.GetFullPath(Environment.ProcessPath ?? ""), Path.GetFullPath(ExeInstalado), StringComparison.OrdinalIgnoreCase);

    /// <summary>Instala/atualiza. Devolve uma frase para mostrar ao usuário, ou null se nada mudou.</summary>
    public static string? Instalar(bool iniciarComWindows)
    {
        if (!OperatingSystem.IsWindows()) return null;
        string? msg = null;
        if (!RodandoDaInstalacao && Environment.ProcessPath != null)
        {
            File.Copy(Environment.ProcessPath, ExeInstalado, overwrite: true);
            CriarAtalho(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), NomeAtalho + ".lnk"));
            CriarAtalho(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), NomeAtalho + ".lnk"));
            msg = $"O programa foi instalado e há um atalho \"{NomeAtalho}\" na Área de Trabalho.\n" +
                  "O arquivo baixado pode ser apagado.";
        }
        IniciarComWindows(iniciarComWindows);
        return msg;
    }

    public static void IniciarComWindows(bool ligar)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var k = Registry.CurrentUser.CreateSubKey(ChaveRun);
        if (ligar) k.SetValue(ValorRun, $"\"{ExeInstalado}\" --auto");
        else if (k.GetValue(ValorRun) != null) k.DeleteValue(ValorRun);
    }

    private static void CriarAtalho(string caminho)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            var tipo = Type.GetTypeFromProgID("WScript.Shell");
            if (tipo == null) return;
            dynamic shell = Activator.CreateInstance(tipo)!;
            dynamic atalho = shell.CreateShortcut(caminho);
            atalho.TargetPath = ExeInstalado;
            atalho.WorkingDirectory = Locais.Home;
            atalho.Description = "Baixa as notas fiscais da SEFAZ para a pasta escolhida";
            atalho.IconLocation = ExeInstalado + ",0";
            atalho.Save();
        }
        catch (Exception e)
        {
            Log.Escrever("Não foi possível criar atalho: " + e.Message);
        }
    }
}
