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
            var menuIniciar = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), NomeAtalho + ".lnk");
            CriarAtalho(menuIniciar);
            var fixado = TentarFixarNaBarra(menuIniciar);
            msg = $"O programa foi instalado e há um atalho \"{NomeAtalho}\" na Área de Trabalho e no menu Iniciar.\n" +
                  (fixado ? "Ele também foi fixado na barra de tarefas.\n"
                          : "Para deixar na barra de tarefas: com o programa aberto, clique com o botão direito no ícone dele lá embaixo e escolha \"Fixar na barra de tarefas\".\n") +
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

    /// <summary>
    /// O Windows 10/11 não deixa programas se fixarem sozinhos na barra de tarefas (só a pessoa pode).
    /// Em algumas versões o comando "taskbarpin" ainda funciona; se não funcionar, a mensagem explica como fazer.
    /// </summary>
    private static bool TentarFixarNaBarra(string atalho)
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(atalho)) return false;
        try
        {
            var fixados = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar", NomeAtalho + ".lnk");
            if (File.Exists(fixados)) return true;
            var tipo = Type.GetTypeFromProgID("Shell.Application");
            if (tipo == null) return false;
            dynamic shell = Activator.CreateInstance(tipo)!;
            dynamic pasta = shell.Namespace(Path.GetDirectoryName(atalho));
            dynamic item = pasta.ParseName(Path.GetFileName(atalho));
            item.InvokeVerb("taskbarpin");
            return File.Exists(fixados);
        }
        catch (Exception e)
        {
            Log.Escrever("Não foi possível fixar na barra de tarefas: " + e.Message);
            return false;
        }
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
