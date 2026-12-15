using System.Text.Json;

namespace BaixaNotas;

/// <summary>Onde o programa guarda configuração, estado e logs.</summary>
public static class Locais
{
    public static string Home
    {
        get
        {
            var env = Environment.GetEnvironmentVariable("BAIXANOTAS_HOME");
            var dir = !string.IsNullOrWhiteSpace(env)
                ? env
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BaixaNotas");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string ArquivoConfig => Path.Combine(Home, "config.json");
    public static string ArquivoEstado => Path.Combine(Home, "estado.json");
    public static string PastaLogs => Directory.CreateDirectory(Path.Combine(Home, "logs")).FullName;
}

public static class Json
{
    public static readonly JsonSerializerOptions Opcoes = new() { WriteIndented = true };

    public static T? Ler<T>(string caminho) where T : class =>
        File.Exists(caminho) ? JsonSerializer.Deserialize<T>(File.ReadAllText(caminho), Opcoes) : null;

    /// <summary>Grava em arquivo temporário e troca, para não corromper o arquivo se o PC desligar no meio.</summary>
    public static void Gravar<T>(string caminho, T valor)
    {
        var tmp = caminho + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(valor, Opcoes));
        File.Move(tmp, caminho, overwrite: true);
    }
}

public class Configuracao
{
    /// <summary>CNPJ (só números) da empresa que recebe as notas. Tem que ser o mesmo do certificado.</summary>
    public string Cnpj { get; set; } = "";

    /// <summary>Nome da empresa (do certificado), para mostrar na tela.</summary>
    public string NomeEmpresa { get; set; } = "";

    /// <summary>Abrir o programa sozinho quando o Windows iniciar.</summary>
    public bool IniciarComWindows { get; set; } = false; // não usado: o programa não abre mais sozinho

    /// <summary>Sigla do estado da empresa (ex.: SP).</summary>
    public string Uf { get; set; } = "SP";

    /// <summary>Certificado instalado no Windows (A1 instalado ou A3 token/cartão), identificado pela impressão digital.</summary>
    public string? CertificadoThumbprint { get; set; }

    /// <summary>Alternativa: caminho de um arquivo .pfx/.p12 (certificado A1).</summary>
    public string? CertificadoArquivo { get; set; }

    /// <summary>Senha do .pfx, protegida com a criptografia do usuário do Windows (DPAPI).</summary>
    public string? CertificadoSenhaProtegida { get; set; }

    /// <summary>Pasta raiz onde as notas são salvas (de preferência dentro do Google Drive).</summary>
    public string PastaDestino { get; set; } = "";

    /// <summary>1 = produção, 2 = homologação (testes da SEFAZ).</summary>
    public int Ambiente { get; set; } = 1;

    /// <summary>Quantas vezes, no máximo, o programa espera 1 hora e tenta de novo quando há notas aguardando liberação.</summary>
    public int MaxCiclos { get; set; } = 3;
    /// <summary>Ficar aberto esperando a SEFAZ liberar as notas (até MaxCiclos vezes). Desligado: faz uma passada e termina.</summary>
    public bool EsperarLiberacao { get; set; } = false;

    public static Configuracao? Carregar() => Json.Ler<Configuracao>(Locais.ArquivoConfig);
    public void Salvar() => Json.Gravar(Locais.ArquivoConfig, this);
}

public class Pendente
{
    public string Chave { get; set; } = "";
    public string Emitente { get; set; } = "";
    public string? NumeroNota { get; set; }
    public string? DataEmissao { get; set; }
    public decimal? Valor { get; set; }
    public DateTimeOffset VistaEm { get; set; }
    public DateTimeOffset? CienciaEm { get; set; }
    public DateTimeOffset? UltimaConsultaPorChave { get; set; }
}

public class ArquivoLido
{
    public string Chave { get; set; } = "";
    public long Tamanho { get; set; }
    public DateTime Modificado { get; set; }
}

public class Estado
{
    /// <summary>Último NSU recebido da SEFAZ. A próxima consulta continua daqui.</summary>
    public string UltNsu { get; set; } = "000000000000000";

    /// <summary>A SEFAZ bloqueia consultas repetidas: quando não há mais nada, só se pode perguntar de novo 1 hora depois.</summary>
    public DateTimeOffset? ProximaConsultaPermitida { get; set; }

    /// <summary>Notas que a SEFAZ avisou (resumo), mas cujo XML completo ainda não chegou.</summary>
    public Dictionary<string, Pendente> Pendentes { get; set; } = new();

    /// <summary>Chave → caminho do arquivo salvo (sem extensão).</summary>
    public Dictionary<string, string> Baixadas { get; set; } = new();

    /// <summary>Cache da varredura da pasta: arquivo → chave lida de dentro do XML (para não reler a cada execução).</summary>
    public Dictionary<string, ArquivoLido> ArquivosLidos { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Quando a última busca terminou e o que trouxe (só para mostrar na tela).</summary>
    public DateTimeOffset? UltimaBusca { get; set; }
    public string? UltimoResultado { get; set; }

    public static Estado Carregar() => Json.Ler<Estado>(Locais.ArquivoEstado) ?? new Estado();
    public void Salvar() => Json.Gravar(Locais.ArquivoEstado, this);
}

public static class Ufs
{
    private static readonly Dictionary<string, int> Codigos = new(StringComparer.OrdinalIgnoreCase)
    {
        ["RO"] = 11, ["AC"] = 12, ["AM"] = 13, ["RR"] = 14, ["PA"] = 15, ["AP"] = 16, ["TO"] = 17,
        ["MA"] = 21, ["PI"] = 22, ["CE"] = 23, ["RN"] = 24, ["PB"] = 25, ["PE"] = 26, ["AL"] = 27,
        ["SE"] = 28, ["BA"] = 29, ["MG"] = 31, ["ES"] = 32, ["RJ"] = 33, ["SP"] = 35, ["PR"] = 41,
        ["SC"] = 42, ["RS"] = 43, ["MS"] = 50, ["MT"] = 51, ["GO"] = 52, ["DF"] = 53,
    };

    public static IEnumerable<string> Siglas => Codigos.Keys.OrderBy(x => x);
    public static bool Valida(string uf) => Codigos.ContainsKey(uf.Trim());
    public static int Codigo(string uf) => Codigos[uf.Trim()];
}
