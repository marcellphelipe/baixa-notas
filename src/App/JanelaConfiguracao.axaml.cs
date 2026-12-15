using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace BaixaNotas;

public partial class JanelaConfiguracao : Window
{
    /// <summary>Disparado quando a configuração é salva.</summary>
    public event Action<Configuracao>? Salvou;

    private readonly Configuracao? _atual;
    private readonly List<CertificadoInfo> _instalados;
    private bool _salvo;

    public JanelaConfiguracao() : this(null, new List<CertificadoInfo>()) { }

    public JanelaConfiguracao(Configuracao? atual, List<CertificadoInfo>? instalados = null)
    {
        InitializeComponent();
        _atual = atual;
        _instalados = instalados ?? Certificados.ListarInstalados();

        ListaCertificados.ItemsSource = _instalados.Count > 0
            ? _instalados.Select(c => c.Descricao).ToList()
            : new List<string> { "Nenhum certificado instalado encontrado" };
        ListaCertificados.SelectedIndex = 0;
        ListaUf.ItemsSource = Ufs.Siglas.ToList();
        Preencher(atual);

        OpcaoArquivo.IsCheckedChanged += (_, _) => AtualizarHabilitados();
        ListaCertificados.SelectionChanged += (_, _) => ResultadoCertificado.IsVisible = false;
        CaixaPfx.TextChanged += (_, _) => ResultadoCertificado.IsVisible = false;
        BotaoProcurar.Click += async (_, _) => await ProcurarPfx();
        BotaoEscolher.Click += async (_, _) => await EscolherPasta();
        BotaoVerificar.Click += async (_, _) => await Montar(exigirPasta: false);
        BotaoSimular.Click += async (_, _) => await Simular();
        BotaoSalvar.Click += async (_, _) => await Salvar();
        BotaoCancelar.Click += (_, _) => Close();
    }

    private void Preencher(Configuracao? c)
    {
        ListaUf.SelectedItem = c?.Uf ?? "SP";
        CaixaCnpj.Text = c != null && c.Cnpj != "" ? Formatar.Cnpj(c.Cnpj) : "";
        IniciarComWindows.IsChecked = c?.IniciarComWindows ?? true;
        IniciarComWindows.IsVisible = OperatingSystem.IsWindows(); // no Mac, ainda não liga sozinho

        var idx = c?.CertificadoThumbprint == null ? -1 : _instalados.FindIndex(i => i.Cert.Thumbprint == c.CertificadoThumbprint);
        if (idx >= 0)
        {
            OpcaoInstalado.IsChecked = true;
            ListaCertificados.SelectedIndex = idx;
        }
        else
        {
            OpcaoArquivo.IsChecked = true;
            CaixaPfx.Text = c?.CertificadoArquivo ?? "";
            if (!string.IsNullOrEmpty(c?.CertificadoSenhaProtegida)) CaixaSenha.Watermark = "(senha já salva)";
        }
        CaixaPasta.Text = c?.PastaDestino is { Length: > 0 } p ? p : SugerirPasta(CaixaPfx.Text) ?? "";
        AtualizarHabilitados();
    }

    private void AtualizarHabilitados()
    {
        var arquivo = OpcaoArquivo.IsChecked == true;
        GrupoArquivo.IsEnabled = arquivo;
        ListaCertificados.IsEnabled = !arquivo && _instalados.Count > 0;
        ResultadoCertificado.IsVisible = false;
    }

    /// <summary>Sugere a pasta "NOTAS FISCAIS" no mesmo drive compartilhado do certificado, ou no "Meu Drive".</summary>
    private static string? SugerirPasta(string? pfx)
    {
        try
        {
            for (var d = string.IsNullOrEmpty(pfx) ? null : new FileInfo(pfx).Directory; d?.Parent != null; d = d.Parent)
                if (d.Parent.Name is "Drives compartilhados" or "Shared drives" && d.Exists)
                {
                    var existente = d.EnumerateDirectories().FirstOrDefault(x => x.Name.Equals("NOTAS FISCAIS", StringComparison.OrdinalIgnoreCase));
                    return existente?.FullName ?? Path.Combine(d.FullName, "NOTAS FISCAIS");
                }
            foreach (var drive in DriveInfo.GetDrives())
            {
                try { if (!drive.IsReady) continue; } catch { continue; }
                foreach (var nome in new[] { "Meu Drive", "My Drive" })
                {
                    var p = Path.Combine(drive.RootDirectory.FullName, nome);
                    if (Directory.Exists(p)) return Path.Combine(p, "NOTAS FISCAIS");
                }
            }
        }
        catch { /* só sugestão */ }
        return null;
    }

    private async Task ProcurarPfx()
    {
        IStorageFolder? inicio = null;
        if (File.Exists(CaixaPfx.Text)) inicio = await StorageProvider.TryGetFolderFromPathAsync(Path.GetDirectoryName(CaixaPfx.Text)!);
        var arquivos = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Escolha o arquivo do certificado digital",
            AllowMultiple = false,
            SuggestedStartLocation = inicio,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Certificado digital (.pfx, .p12)") { Patterns = new[] { "*.pfx", "*.p12" } },
                FilePickerFileTypes.All,
            },
        });
        var caminho = arquivos.FirstOrDefault()?.TryGetLocalPath();
        if (caminho == null) return;
        CaixaPfx.Text = caminho;
        CaixaSenha.Watermark = "";
        if (string.IsNullOrWhiteSpace(CaixaPasta.Text)) CaixaPasta.Text = SugerirPasta(caminho) ?? "";
    }

    private async Task EscolherPasta()
    {
        IStorageFolder? inicio = null;
        var atual = CaixaPasta.Text ?? "";
        if (Directory.Exists(atual)) inicio = await StorageProvider.TryGetFolderFromPathAsync(atual);
        else if (Directory.Exists(Path.GetDirectoryName(atual))) inicio = await StorageProvider.TryGetFolderFromPathAsync(Path.GetDirectoryName(atual)!);
        var pastas = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Escolha a pasta NOTAS FISCAIS",
            AllowMultiple = false,
            SuggestedStartLocation = inicio,
        });
        var caminho = pastas.FirstOrDefault()?.TryGetLocalPath();
        if (caminho != null) CaixaPasta.Text = caminho;
    }

    /// <summary>Mostra o resultado da verificação do certificado (verde, âmbar ou vermelho).</summary>
    public void MostrarCertificado(TipoDialogo tipo, string texto)
    {
        var (icone, cor, fundo) = tipo switch
        {
            TipoDialogo.Sucesso => (Icones.Escudo, Cores.Verde, Cores.VerdeClaro),
            TipoDialogo.Aviso => (Icones.Alerta, Cores.Ambar, Cores.AmbarClaro),
            _ => (Icones.Erro, Cores.Vermelho, Cores.VermelhoClaro),
        };
        ResultadoCertificado.Background = fundo;
        IconeCertificado.Content = Icones.Criar(icone, cor, 18);
        TextoCertificado.Text = texto;
        TextoCertificado.Foreground = cor;
        ResultadoCertificado.IsVisible = true;
    }

    /// <summary>Monta a configuração a partir da tela, verificando o certificado. Devolve null (e mostra o motivo) se algo estiver errado.</summary>
    private async Task<Configuracao?> Montar(bool exigirPasta)
    {
        var cfg = new Configuracao
        {
            Uf = ListaUf.SelectedItem as string ?? "SP",
            IniciarComWindows = IniciarComWindows.IsChecked == true,
            Ambiente = _atual?.Ambiente ?? 1,
            MaxCiclos = _atual?.MaxCiclos ?? 3,
            PastaDestino = (CaixaPasta.Text ?? "").Trim().Trim('"'),
        };

        try
        {
            CertificadoInfo info;
            if (OpcaoArquivo.IsChecked == true)
            {
                var arquivo = (CaixaPfx.Text ?? "").Trim().Trim('"');
                if (!File.Exists(arquivo)) throw new ErroAmigavel("Escolha o arquivo do certificado (.pfx) em \"Procurar…\".");
                string senha;
                if (!string.IsNullOrEmpty(CaixaSenha.Text)) senha = CaixaSenha.Text;
                else if (_atual?.CertificadoArquivo == arquivo && _atual.CertificadoSenhaProtegida != null) senha = Senhas.Revelar(_atual.CertificadoSenhaProtegida) ?? "";
                else throw new ErroAmigavel("Digite a senha do certificado.");
                X509Certificate2 cert;
                try { cert = new X509Certificate2(arquivo, senha, X509KeyStorageFlags.UserKeySet); }
                catch (CryptographicException) { throw new ErroAmigavel("Senha do certificado incorreta (ou arquivo inválido)."); }
                info = Certificados.Descrever(cert);
                cfg.CertificadoArquivo = Path.GetFullPath(arquivo);
                cfg.CertificadoSenhaProtegida = Senhas.Proteger(senha);
            }
            else
            {
                if (_instalados.Count == 0) throw new ErroAmigavel("Nenhum certificado instalado foi encontrado. Use a opção do arquivo .pfx.");
                info = _instalados[Math.Max(0, ListaCertificados.SelectedIndex)];
                cfg.CertificadoThumbprint = info.Cert.Thumbprint;
            }

            if (!info.Cert.HasPrivateKey) throw new ErroAmigavel("Esse certificado não tem a chave privada, então não serve para acessar a SEFAZ.");
            var cnpj = info.Cnpj ?? new string((CaixaCnpj.Text ?? "").Where(char.IsAsciiDigit).ToArray());
            if (cnpj.Length != 14) throw new ErroAmigavel("Não encontrei o CNPJ no certificado. Digite o CNPJ da empresa.");
            cfg.Cnpj = cnpj;
            cfg.NomeEmpresa = info.Nome;
            CaixaCnpj.Text = Formatar.Cnpj(cnpj);

            var validade = info.Cert.NotAfter;
            if (validade < DateTime.Now)
            {
                MostrarCertificado(TipoDialogo.Erro, $"{info.Nome} — VENCIDO em {validade:dd/MM/yyyy}. É preciso renovar o certificado.");
                return null;
            }
            MostrarCertificado(validade < DateTime.Now.AddDays(30) ? TipoDialogo.Aviso : TipoDialogo.Sucesso,
                $"{info.Nome}\nCNPJ {Formatar.Cnpj(cnpj)} · válido até {validade:dd/MM/yyyy}" + (validade < DateTime.Now.AddDays(30) ? " (vence em breve!)" : ""));

            if (exigirPasta)
            {
                if (string.IsNullOrWhiteSpace(cfg.PastaDestino)) throw new ErroAmigavel("Escolha a pasta onde as notas serão salvas.");
                try { Directory.CreateDirectory(cfg.PastaDestino); }
                catch (Exception e) { throw new ErroAmigavel("Não consegui criar a pasta das notas: " + e.Message); }
                cfg.PastaDestino = Path.GetFullPath(cfg.PastaDestino);
            }
            return cfg;
        }
        catch (ErroAmigavel e)
        {
            MostrarCertificado(TipoDialogo.Erro, e.Message);
            return null;
        }
    }

    private async Task Simular()
    {
        var cfg = await Montar(exigirPasta: false);
        if (cfg == null) return;
        await new JanelaSimulacao(cfg).ShowDialog(this);
    }

    private async Task Salvar()
    {
        var cfg = await Montar(exigirPasta: true);
        if (cfg == null) return;
        cfg.Salvar();
        Log.Escrever($"Configuração salva: CNPJ {cfg.Cnpj}, pasta {cfg.PastaDestino}");
        try
        {
            var msg = Instalacao.Instalar(cfg.IniciarComWindows);
            if (msg != null) await Dialogo.Mostrar(this, "Programa instalado", msg, TipoDialogo.Sucesso);
        }
        catch (Exception e)
        {
            Log.Escrever("Falha na instalação: " + e);
            await Dialogo.Mostrar(this, "Configuração salva", "Mas não consegui instalar o programa no computador: " + e.Message, TipoDialogo.Aviso);
        }
        _salvo = true;
        Salvou?.Invoke(cfg);
        Close();
    }

    public bool FoiSalvo => _salvo;
}
