using System.Globalization;
using System.Text;

namespace BaixaNotas;

/// <summary>Código de barras Code 128 conjunto C (só dígitos, em pares) — o usado na chave de acesso do DANFE.</summary>
public static class Code128
{
    private static readonly string[] Padroes =
    {
        "212222","222122","222221","121223","121322","131222","122213","122312","132212","221213",
        "221312","231212","112232","122132","122231","113222","123122","123221","223211","221132",
        "221231","213212","223112","312131","311222","321122","321221","312212","322112","322211",
        "212123","212321","232121","111323","131123","131321","112313","132113","132311","211313",
        "231113","231311","112133","112331","132131","113123","113321","133121","313121","211331",
        "231131","213113","213311","213131","311123","311321","331121","312113","312311","332111",
        "314111","221411","431111","111224","111422","121124","121421","141122","141221","112214",
        "112412","122114","122411","142112","142211","241211","221114","413111","241112","134111",
        "111242","121142","121241","114212","124112","124211","411212","421112","421211","212141",
        "214121","412121","111143","111341","131141","114113","114311","411113","411311","113141",
        "114131","311141","411131","211412","211214","211232","2331112",
    };

    /// <summary>Larguras alternadas barra/espaço, começando por barra.</summary>
    public static List<int> Larguras(string digitos)
    {
        if (digitos.Length % 2 != 0 || !digitos.All(char.IsAsciiDigit))
            throw new ArgumentException("Code 128C exige número par de dígitos.");
        var codigos = new List<int> { 105 }; // Start C
        for (int i = 0; i < digitos.Length; i += 2) codigos.Add(int.Parse(digitos.AsSpan(i, 2)));
        var soma = codigos[0];
        for (int i = 1; i < codigos.Count; i++) soma += codigos[i] * i;
        codigos.Add(soma % 103);
        codigos.Add(106); // Stop
        return codigos.SelectMany(c => Padroes[c].Select(ch => ch - '0')).ToList();
    }

    public static string Svg(string digitos, int altura = 40)
    {
        var larguras = Larguras(digitos);
        const int zona = 10; // zona de silêncio
        var total = larguras.Sum() + 2 * zona;
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture,
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {total} {altura}\" preserveAspectRatio=\"none\">");
        int x = zona;
        for (int i = 0; i < larguras.Count; i++)
        {
            if (i % 2 == 0) sb.Append(CultureInfo.InvariantCulture, $"<rect x=\"{x}\" y=\"0\" width=\"{larguras[i]}\" height=\"{altura}\" fill=\"#000\"/>");
            x += larguras[i];
        }
        sb.Append("</svg>");
        return sb.ToString();
    }
}
