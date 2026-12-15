using System.Text.RegularExpressions;

namespace BaixaNotas;

/// <summary>
/// Organização das pastas no padrão do escritório: PASTA\2026\11 - NF NOVEMBRO 26.
/// Se a pasta do ano ou do mês já existir (reconhecida pelo número no início do nome, ex.: "06 - NG JUNHO 26"),
/// usa a que existe, do jeito que estiver escrita. Só cria uma nova quando não houver.
/// </summary>
public static class PastasDoMes
{
    public static string NomePadrao(DateTimeOffset data) =>
        $"{data:MM} - NF {Formatar.NomeMes(data.Month).ToUpperInvariant()} {data:yy}";

    /// <summary>Caminho da pasta do mês (não cria a pasta).</summary>
    public static string Localizar(string raiz, DateTimeOffset data)
    {
        var ano = Existente(raiz, new Regex($@"^{data:yyyy}(\D|$)")) ?? Path.Combine(raiz, data.ToString("yyyy"));
        var mes = Existente(ano, new Regex($@"^0*{data.Month}\s*[-–_.]")) ?? Path.Combine(ano, NomePadrao(data));
        return mes;
    }

    private static string? Existente(string pai, Regex padrao)
    {
        if (!Directory.Exists(pai)) return null;
        return Directory.EnumerateDirectories(pai)
            .Where(d => padrao.IsMatch(Path.GetFileName(d)))
            .OrderBy(d => Path.GetFileName(d).Length) // se houver mais de uma, a de nome mais simples
            .FirstOrDefault();
    }
}
