using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;

namespace BaixaNotas;

public record CertificadoInfo(X509Certificate2 Cert, string? Cnpj, string Nome)
{
    public string Descricao =>
        $"{Nome} — CNPJ {Formatar.Cnpj(Cnpj ?? "?")} — válido até {Cert.NotAfter:dd/MM/yyyy}";
}

public static class Certificados
{
    /// <summary>Certificados com chave privada no repositório do Windows (usuário e máquina).</summary>
    public static List<CertificadoInfo> ListarInstalados()
    {
        var lista = new List<CertificadoInfo>();
        foreach (var local in new[] { StoreLocation.CurrentUser, StoreLocation.LocalMachine })
        {
            try
            {
                using var store = new X509Store(StoreName.My, local);
                store.Open(OpenFlags.ReadOnly);
                foreach (var c in store.Certificates)
                {
                    if (!c.HasPrivateKey || c.NotAfter < DateTime.Now) continue;
                    if (lista.Any(x => x.Cert.Thumbprint == c.Thumbprint)) continue;
                    lista.Add(Descrever(c));
                }
            }
            catch (CryptographicException) { /* repositório inacessível: ignora */ }
        }
        // e-CNPJ primeiro
        return lista.OrderByDescending(x => x.Cnpj != null).ThenBy(x => x.Nome).ToList();
    }

    public static CertificadoInfo Descrever(X509Certificate2 c)
    {
        var cn = c.GetNameInfo(X509NameType.SimpleName, false) ?? c.Subject;
        // e-CNPJ ICP-Brasil: "RAZAO SOCIAL LTDA:12345678000199"
        var m = Regex.Match(cn, @"^(.*?):(\d{14})$");
        if (m.Success) return new CertificadoInfo(c, m.Groups[2].Value, m.Groups[1].Value.Trim());
        return new CertificadoInfo(c, CnpjDaExtensao(c), cn);
    }

    /// <summary>CNPJ no campo otherName 2.16.76.1.3.3 do certificado ICP-Brasil.</summary>
    private static string? CnpjDaExtensao(X509Certificate2 c)
    {
        var san = c.Extensions["2.5.29.17"];
        if (san == null) return null;
        var bytes = san.RawData;
        var oid = new byte[] { 0x06, 0x05, 0x60, 0x4C, 0x01, 0x03, 0x03 }; // 2.16.76.1.3.3
        for (int i = 0; i + oid.Length < bytes.Length; i++)
        {
            if (!bytes.AsSpan(i, oid.Length).SequenceEqual(oid)) continue;
            var resto = Encoding.ASCII.GetString(bytes, i + oid.Length, Math.Min(40, bytes.Length - i - oid.Length));
            var d = Regex.Match(resto, @"\d{14}");
            if (d.Success) return d.Value;
        }
        return null;
    }

    public static X509Certificate2 Carregar(Configuracao cfg)
    {
        if (!string.IsNullOrWhiteSpace(cfg.CertificadoArquivo))
        {
            var senha = Senhas.Revelar(cfg.CertificadoSenhaProtegida);
            return new X509Certificate2(cfg.CertificadoArquivo, senha,
                X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable);
        }

        if (string.IsNullOrWhiteSpace(cfg.CertificadoThumbprint))
            throw new ErroAmigavel("Nenhum certificado configurado. Rode o programa com --configurar.");

        foreach (var local in new[] { StoreLocation.CurrentUser, StoreLocation.LocalMachine })
        {
            using var store = new X509Store(StoreName.My, local);
            store.Open(OpenFlags.ReadOnly);
            var achados = store.Certificates.Find(X509FindType.FindByThumbprint, cfg.CertificadoThumbprint, false);
            if (achados.Count > 0) return achados[0];
        }
        throw new ErroAmigavel(
            "O certificado digital configurado não foi encontrado neste computador.\n" +
            "Se for um token/cartão (A3), confira se ele está conectado. Se o certificado foi renovado, " +
            "rode o programa com --configurar e escolha o novo.");
    }
}

/// <summary>Protege a senha do .pfx com a conta do Windows, para não ficar em texto puro no disco.</summary>
public static class Senhas
{
    public static string Proteger(string senha)
    {
        var bytes = Encoding.UTF8.GetBytes(senha);
        if (OperatingSystem.IsWindows())
            return "dpapi:" + Convert.ToBase64String(ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));
        if (OperatingSystem.IsMacOS())
        {
            // no Mac a senha fica no app Chaves (Keychain), não no arquivo de configuração
            Security("add-generic-password", "-U", "-a", ContaChaves, "-s", ServicoChaves, "-w", senha);
            return "keychain:";
        }
        return "b64:" + Convert.ToBase64String(bytes); // só para testes fora do Windows e do Mac
    }

    private const string ServicoChaves = "BaixaNotas certificado";
    private static string ContaChaves => Environment.UserName;

    private static string Security(params string[] argumentos)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("/usr/bin/security") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in argumentos) psi.ArgumentList.Add(a);
        using var p = System.Diagnostics.Process.Start(psi)!;
        var saida = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0)
            throw new ErroAmigavel("Não foi possível usar o app Chaves (Keychain) para a senha do certificado. Abra as Configurações e salve de novo.");
        return saida.TrimEnd('\n');
    }

    public static string? Revelar(string? protegida)
    {
        if (string.IsNullOrEmpty(protegida)) return null;
        if (protegida.StartsWith("dpapi:") && OperatingSystem.IsWindows())
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(protegida[6..]), null, DataProtectionScope.CurrentUser));
        if (protegida == "keychain:" && OperatingSystem.IsMacOS())
            return Security("find-generic-password", "-a", ContaChaves, "-s", ServicoChaves, "-w");
        if (protegida.StartsWith("b64:"))
            return Encoding.UTF8.GetString(Convert.FromBase64String(protegida[4..]));
        throw new ErroAmigavel("Não foi possível ler a senha do certificado. Rode o programa com --configurar.");
    }
}

/// <summary>Erro com mensagem pronta para mostrar ao usuário.</summary>
public class ErroAmigavel(string mensagem) : Exception(mensagem);
