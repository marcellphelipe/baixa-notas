using System.Security.Cryptography.X509Certificates;

namespace BaixaNotas;

public class JanelaConfiguracao : Form
{
    public Configuracao? Resultado { get; private set; }

    private readonly Configuracao? _atual;
    private readonly RadioButton _rbArquivo = new() { Text = "Arquivo do certificado (.pfx / .p12)", AutoSize = true, Margin = new Padding(0, 6, 0, 2) };
    private readonly RadioButton _rbInstalado = new() { Text = "Certificado instalado no Windows ou token/cartão (A3)", AutoSize = true, Margin = new Padding(0, 10, 0, 2) };
    private readonly TextBox _txtPfx = new() { Dock = DockStyle.Fill };
    private readonly TextBox _txtSenha = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true };
    private readonly ComboBox _cmbCerts = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly Label _lblCert = Estilo.Rotulo("", Estilo.Normal);
    private readonly TextBox _txtCnpj = new() { Width = 200 };
    private readonly ComboBox _cmbUf = new() { Width = 80, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox _txtPasta = new() { Dock = DockStyle.Fill };
    private readonly CheckBox _chkIniciar = new() { Text = "Abrir sozinho e buscar as notas quando o computador ligar", AutoSize = true, Checked = true, Margin = new Padding(0, 12, 0, 4) };
    private readonly List<CertificadoInfo> _instalados;

    public JanelaConfiguracao(Configuracao? atual)
    {
        _atual = atual;
        Text = "Configuração — Baixar Notas Fiscais";
        Font = Estilo.Normal;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(820, 640);
        MinimumSize = new Size(700, 600);
        BackColor = Color.White;
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);

        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Padding = new Padding(20, 14, 20, 14), AutoScroll = true };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        void Linha(Control c, int col = 0, int span = 3) { t.Controls.Add(c, col, t.RowCount); t.SetColumnSpan(c, span); t.RowCount++; }
        void Campo(string rotulo, Control campo, Control? extra = null)
        {
            var r = t.RowCount;
            var l = Estilo.Rotulo(rotulo);
            l.Anchor = AnchorStyles.Left;
            l.Margin = new Padding(20, 6, 10, 6);
            t.Controls.Add(l, 0, r);
            campo.Margin = new Padding(0, 4, 8, 4);
            t.Controls.Add(campo, 1, r);
            if (extra != null) { extra.Margin = new Padding(0, 2, 0, 2); t.Controls.Add(extra, 2, r); }
            else t.SetColumnSpan(campo, 2);
            t.RowCount++;
        }
        Label Secao(string s) { var l = Estilo.Rotulo(s, Estilo.Grande); l.Margin = new Padding(0, 16, 0, 2); return l; }

        Linha(Estilo.Rotulo("Configuração", Estilo.Titulo));
        Linha(Estilo.Rotulo("Preencha uma vez só. Depois, é só clicar em \"Buscar notas agora\".", Estilo.Normal, Estilo.Cinza));

        Linha(Secao("1. Certificado digital da empresa"));
        Linha(_rbArquivo);
        var procurar = Estilo.Botao("Procurar...");
        procurar.Margin = new Padding(0);
        Campo("Arquivo:", _txtPfx, procurar);
        Campo("Senha:", _txtSenha);
        Linha(_rbInstalado);
        Campo("Certificado:", _cmbCerts);
        var verificar = Estilo.Botao("Verificar certificado");
        verificar.Margin = new Padding(20, 8, 0, 4);
        Linha(verificar);
        _lblCert.Margin = new Padding(20, 4, 0, 4);
        Linha(_lblCert);
        Campo("CNPJ:", _txtCnpj);
        Campo("Estado:", _cmbUf);

        Linha(Secao("2. Pasta onde salvar as notas"));
        var escolher = Estilo.Botao("Escolher...");
        escolher.Margin = new Padding(0);
        Campo("Pasta:", _txtPasta, escolher);
        var exemplo = Estilo.Rotulo(@"Escolha a pasta NOTAS FISCAIS. As notas vão para a pasta do mês que já existe (ex.: 2026\11 - NF NOVEMBRO 26); se não existir, ela é criada nesse padrão.", Estilo.Pequena, Estilo.Cinza);
        exemplo.Margin = new Padding(20, 0, 0, 4);
        Linha(exemplo);
        Linha(_chkIniciar);

        t.RowStyles.Clear();
        for (int i = 0; i < t.RowCount; i++) t.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        // rodapé com os botões
        var simular = Estilo.Botao("Simular (testar sem baixar)");
        var salvar = Estilo.Botao("Salvar", principal: true);
        var cancelar = Estilo.Botao("Cancelar");
        salvar.Margin = new Padding(10, 0, 0, 0);
        cancelar.Margin = new Padding(10, 6, 0, 0);
        simular.Margin = new Padding(0, 6, 0, 0);
        var rodape = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(20, 10, 20, 14), BackColor = Color.FromArgb(245, 245, 245) };
        rodape.Controls.AddRange(new Control[] { salvar, cancelar, simular });
        Controls.Add(t);
        Controls.Add(rodape);
        AcceptButton = salvar;
        CancelButton = cancelar;

        // dados
        _instalados = Certificados.ListarInstalados();
        _cmbCerts.Items.AddRange(_instalados.Select(c => (object)c.Descricao).ToArray());
        if (_instalados.Count == 0) { _cmbCerts.Items.Add("(nenhum certificado instalado encontrado)"); _cmbCerts.Enabled = false; }
        _cmbCerts.SelectedIndex = 0;
        _cmbUf.Items.AddRange(Ufs.Siglas.Cast<object>().ToArray());
        Preencher(atual);

        // eventos
        procurar.Click += (_, _) => ProcurarPfx();
        escolher.Click += (_, _) => EscolherPasta();
        verificar.Click += (_, _) => Montar(exigirPasta: false, mostrarErro: true);
        _rbArquivo.CheckedChanged += (_, _) => AtualizarHabilitados();
        _cmbCerts.SelectedIndexChanged += (_, _) => { if (_rbInstalado.Checked) _lblCert.Text = ""; };
        simular.Click += (_, _) => Simular();
        salvar.Click += (_, _) => Salvar();
        cancelar.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
    }

    private void Preencher(Configuracao? c)
    {
        _cmbUf.SelectedItem = c?.Uf ?? "SP";
        _txtCnpj.Text = c != null ? Formatar.Cnpj(c.Cnpj) : "";
        _chkIniciar.Checked = c?.IniciarComWindows ?? true;

        var idx = c?.CertificadoThumbprint == null ? -1 : _instalados.FindIndex(i => i.Cert.Thumbprint == c.CertificadoThumbprint);
        if (idx >= 0)
        {
            _rbInstalado.Checked = true;
            _cmbCerts.SelectedIndex = idx;
        }
        else
        {
            _rbArquivo.Checked = true;
            _txtPfx.Text = c?.CertificadoArquivo ?? "";
            if (!string.IsNullOrEmpty(c?.CertificadoSenhaProtegida)) _txtSenha.PlaceholderText = "(senha já salva)";
        }

        _txtPasta.Text = c?.PastaDestino is { Length: > 0 } p ? p : SugerirPasta(_txtPfx.Text) ?? "";
        AtualizarHabilitados();
    }

    private void AtualizarHabilitados()
    {
        _txtPfx.Enabled = _txtSenha.Enabled = _rbArquivo.Checked;
        _cmbCerts.Enabled = _rbInstalado.Checked && _instalados.Count > 0;
        _lblCert.Text = "";
    }

    /// <summary>Sugere "Notas Fiscais" no mesmo drive compartilhado do certificado, ou no "Meu Drive".</summary>
    private static string? SugerirPasta(string pfx)
    {
        try
        {
            for (var d = string.IsNullOrEmpty(pfx) ? null : new FileInfo(pfx).Directory; d?.Parent != null; d = d.Parent)
                if (d.Parent.Name is "Drives compartilhados" or "Shared drives" && d.Exists)
                    return Path.Combine(d.FullName, "Notas Fiscais");
            foreach (var drive in DriveInfo.GetDrives())
            {
                try { if (!drive.IsReady) continue; } catch { continue; }
                foreach (var nome in new[] { "Meu Drive", "My Drive" })
                {
                    var p = Path.Combine(drive.RootDirectory.FullName, nome);
                    if (Directory.Exists(p)) return Path.Combine(p, "Notas Fiscais");
                }
            }
        }
        catch { /* só sugestão */ }
        return null;
    }

    private void ProcurarPfx()
    {
        using var d = new OpenFileDialog { Title = "Escolha o arquivo do certificado digital", Filter = "Certificado digital (*.pfx;*.p12)|*.pfx;*.p12|Todos os arquivos|*.*" };
        if (File.Exists(_txtPfx.Text)) d.InitialDirectory = Path.GetDirectoryName(_txtPfx.Text);
        if (d.ShowDialog(this) != DialogResult.OK) return;
        _txtPfx.Text = d.FileName;
        _txtSenha.PlaceholderText = "";
        _lblCert.Text = "";
        if (string.IsNullOrWhiteSpace(_txtPasta.Text)) _txtPasta.Text = SugerirPasta(d.FileName) ?? "";
    }

    private void EscolherPasta()
    {
        using var d = new FolderBrowserDialog { Description = "Escolha a pasta onde as notas fiscais serão salvas", UseDescriptionForTitle = true, ShowNewFolderButton = true };
        if (Directory.Exists(_txtPasta.Text)) d.SelectedPath = _txtPasta.Text;
        else if (Directory.Exists(Path.GetDirectoryName(_txtPasta.Text))) d.SelectedPath = Path.GetDirectoryName(_txtPasta.Text)!;
        if (d.ShowDialog(this) == DialogResult.OK) _txtPasta.Text = d.SelectedPath;
    }

    /// <summary>Monta a configuração a partir da tela, verificando o certificado. Devolve null (e mostra o motivo) se algo estiver errado.</summary>
    private Configuracao? Montar(bool exigirPasta, bool mostrarErro)
    {
        var cfg = new Configuracao
        {
            Uf = _cmbUf.SelectedItem as string ?? "SP",
            IniciarComWindows = _chkIniciar.Checked,
            Ambiente = _atual?.Ambiente ?? 1,
            MaxCiclos = _atual?.MaxCiclos ?? 3,
            PastaDestino = _txtPasta.Text.Trim().Trim('"'),
        };

        CertificadoInfo info;
        try
        {
            if (_rbArquivo.Checked)
            {
                var arquivo = _txtPfx.Text.Trim().Trim('"');
                if (!File.Exists(arquivo)) throw new ErroAmigavel("Escolha o arquivo do certificado (.pfx).");
                string senha;
                if (_txtSenha.Text.Length > 0) senha = _txtSenha.Text;
                else if (_atual?.CertificadoArquivo == arquivo && _atual.CertificadoSenhaProtegida != null) senha = Senhas.Revelar(_atual.CertificadoSenhaProtegida) ?? "";
                else throw new ErroAmigavel("Digite a senha do certificado.");
                X509Certificate2 cert;
                try { cert = new X509Certificate2(arquivo, senha, X509KeyStorageFlags.UserKeySet); }
                catch (System.Security.Cryptography.CryptographicException) { throw new ErroAmigavel("Senha do certificado incorreta (ou arquivo inválido)."); }
                info = Certificados.Descrever(cert);
                cfg.CertificadoArquivo = Path.GetFullPath(arquivo);
                cfg.CertificadoSenhaProtegida = Senhas.Proteger(senha);
            }
            else
            {
                if (_instalados.Count == 0) throw new ErroAmigavel("Nenhum certificado instalado foi encontrado. Use a opção do arquivo .pfx.");
                info = _instalados[_cmbCerts.SelectedIndex];
                cfg.CertificadoThumbprint = info.Cert.Thumbprint;
            }

            if (!info.Cert.HasPrivateKey) throw new ErroAmigavel("Esse certificado não tem a chave privada, então não serve para acessar a SEFAZ.");

            var cnpj = info.Cnpj ?? new string(_txtCnpj.Text.Where(char.IsAsciiDigit).ToArray());
            if (cnpj.Length != 14) throw new ErroAmigavel("Não encontrei o CNPJ no certificado. Digite o CNPJ da empresa.");
            cfg.Cnpj = cnpj;
            cfg.NomeEmpresa = info.Nome;
            _txtCnpj.Text = Formatar.Cnpj(cnpj);

            var vencido = info.Cert.NotAfter < DateTime.Now;
            var venceLogo = !vencido && info.Cert.NotAfter < DateTime.Now.AddDays(30);
            _lblCert.Text = vencido
                ? $"✖ {info.Nome} — VENCIDO em {info.Cert.NotAfter:dd/MM/yyyy}. É preciso renovar o certificado."
                : $"✔ {info.Nome} — CNPJ {Formatar.Cnpj(cnpj)} — válido até {info.Cert.NotAfter:dd/MM/yyyy}" + (venceLogo ? "  (vence em breve!)" : "");
            _lblCert.ForeColor = vencido ? Estilo.Vermelho : venceLogo ? Estilo.Laranja : Estilo.Verde;
            if (vencido) return null;

            if (exigirPasta)
            {
                if (string.IsNullOrWhiteSpace(cfg.PastaDestino)) throw new ErroAmigavel("Escolha a pasta onde as notas serão salvas.");
                try { Directory.CreateDirectory(cfg.PastaDestino); }
                catch (Exception e) { throw new ErroAmigavel("Não consegui criar a pasta das notas:\n" + e.Message); }
                cfg.PastaDestino = Path.GetFullPath(cfg.PastaDestino);
            }
            return cfg;
        }
        catch (ErroAmigavel e)
        {
            if (mostrarErro || _lblCert.Text == "")
            {
                _lblCert.Text = "✖ " + e.Message.Split('\n')[0];
                _lblCert.ForeColor = Estilo.Vermelho;
            }
            MessageBox.Show(this, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return null;
        }
    }

    private void Simular()
    {
        var cfg = Montar(exigirPasta: false, mostrarErro: true);
        if (cfg == null) return;
        using var j = new JanelaSimulacao(cfg);
        j.ShowDialog(this);
    }

    private void Salvar()
    {
        var cfg = Montar(exigirPasta: true, mostrarErro: true);
        if (cfg == null) return;
        cfg.Salvar();
        Log.Escrever($"Configuração salva: CNPJ {cfg.Cnpj}, pasta {cfg.PastaDestino}");
        try
        {
            var msg = Instalacao.Instalar(cfg.IniciarComWindows);
            if (msg != null) MessageBox.Show(this, msg, "Pronto!", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception e)
        {
            Log.Escrever("Falha na instalação: " + e);
            MessageBox.Show(this, "A configuração foi salva, mas não consegui instalar o programa no computador:\n" + e.Message,
                Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        Resultado = cfg;
        DialogResult = DialogResult.OK;
        Close();
    }
}
