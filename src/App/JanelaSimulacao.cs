namespace BaixaNotas;

/// <summary>Mostra as notas que a SEFAZ tem para o CNPJ, sem registrar nada e sem salvar arquivos.</summary>
public class JanelaSimulacao : Form
{
    private readonly Configuracao _cfg;
    private readonly Label _status = Estilo.Rotulo("Consultando a SEFAZ...", Estilo.Grande);
    private readonly ProgressBar _barra = new() { Style = ProgressBarStyle.Marquee, Height = 10, Dock = DockStyle.Top, MarqueeAnimationSpeed = 30 };
    private readonly ListView _lista = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, GridLines = true, Font = Estilo.Normal };
    private readonly Label _rodape = Estilo.Rotulo("", Estilo.Normal, Estilo.Cinza);
    private readonly Button _fechar = Estilo.Botao("Fechar");
    private readonly CancellationTokenSource _cts = new();

    public JanelaSimulacao(Configuracao cfg)
    {
        _cfg = cfg;
        Text = "Simulação — nada é baixado nem registrado";
        Font = Estilo.Normal;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(900, 560);
        MinimumSize = new Size(640, 400);
        BackColor = Color.White;

        _lista.Columns.Add("Data", 100);
        _lista.Columns.Add("NF", 90, HorizontalAlignment.Right);
        _lista.Columns.Add("Fornecedor", 330);
        _lista.Columns.Add("Valor (R$)", 110, HorizontalAlignment.Right);
        _lista.Columns.Add("Situação", 230);

        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(20, 14, 20, 14) };
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.Controls.Add(_status, 0, 0);
        t.Controls.Add(_barra, 0, 1);
        t.Controls.Add(_lista, 0, 2);
        t.Controls.Add(_rodape, 0, 3);
        _fechar.Anchor = AnchorStyles.Right;
        _fechar.Margin = new Padding(0, 8, 0, 0);
        t.Controls.Add(_fechar, 0, 4);
        Controls.Add(t);
        CancelButton = _fechar;

        Resize += (_, _) => _rodape.MaximumSize = _status.MaximumSize = new Size(Math.Max(200, ClientSize.Width - 50), 0);
        _fechar.Click += (_, _) => Close();
        FormClosing += (_, _) => _cts.Cancel();
        Shown += async (_, _) => await Rodar();
    }

    private async Task Rodar()
    {
        ResultadoSimulacao? res = null;
        string? erro = null;
        try
        {
            res = await Task.Run(async () =>
            {
                using var cert = Certificados.Carregar(_cfg);
                using var sefaz = new SefazHttp(_cfg, cert, Log.Escrever);
                return await Simulacao.RodarAsync(_cfg, Estado.Carregar(), sefaz, m => this.NaTela(() => _status.Text = m), ct: _cts.Token);
            }, _cts.Token);
        }
        catch (OperationCanceledException) { return; }
        catch (ErroAmigavel e) { erro = e.Message; }
        catch (ErroSefaz e) { erro = $"A SEFAZ recusou o pedido: {e.Message}"; }
        catch (Exception e) { erro = "Erro inesperado: " + e.Message; }
        if (IsDisposed) return;
        _barra.Visible = false;

        if (erro != null)
        {
            Log.Escrever("[simulação] ERRO: " + erro);
            _status.Text = "✖ A simulação falhou";
            _status.ForeColor = Estilo.Vermelho;
            _rodape.Text = erro + $"\n\nRegistro detalhado em: {Locais.PastaLogs}";
            _rodape.ForeColor = Estilo.Vermelho;
            return;
        }

        foreach (var i in res!.Itens)
        {
            var linha = new ListViewItem(new[] { i.Data, i.Numero, i.Emitente, i.Valor, i.Situacao });
            if (i.Situacao.StartsWith("Cancel")) linha.ForeColor = Estilo.Laranja;
            _lista.Items.Add(linha);
        }

        var conexao = res.ConsultouSefaz ? "✔ Certificado e conexão com a SEFAZ funcionando. " : "";
        _status.Text = res.Itens.Count == 0 ? conexao + "Nenhuma nota encontrada." : conexao + $"{res.Itens.Count} nota(s) encontrada(s).";
        _status.ForeColor = res.ConsultouSefaz ? Estilo.Verde : SystemColors.ControlText;
        _rodape.Text = (res.Aviso != null ? res.Aviso + "\n" : "") +
            "Nada foi baixado nem registrado na SEFAZ. Depois de salvar a configuração, clique em \"Buscar notas agora\": " +
            "essas notas serão salvas na pasta escolhida (sem precisar consultar a SEFAZ de novo). " +
            "As que estão \"aguardando liberação\" chegam cerca de 1 hora depois.";
    }
}
