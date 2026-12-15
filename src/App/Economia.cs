using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;

namespace BaixaNotas;

/// <summary>Para o programa atrapalhar o mínimo possível num computador modesto.</summary>
public static class Economia
{
    /// <summary>Prioridade abaixo do normal: o Windows dá preferência aos outros programas (banco, navegador...).</summary>
    public static void PrioridadeBaixa()
    {
        try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; }
        catch (Exception e) { Log.Escrever("Não consegui baixar a prioridade: " + e.Message); }
    }

    /// <summary>Depois de uma busca (que gera PDFs), devolve ao Windows a memória que não está mais em uso.</summary>
    public static void LiberarMemoria()
    {
        try
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            if (OperatingSystem.IsWindows()) EmptyWorkingSet(Process.GetCurrentProcess().Handle);
        }
        catch (Exception e) { Log.Escrever("Não consegui liberar memória: " + e.Message); }
    }

    [DllImport("psapi.dll")]
    private static extern bool EmptyWorkingSet(IntPtr processo);
}
