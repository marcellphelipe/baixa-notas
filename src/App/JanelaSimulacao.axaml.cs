using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace BaixaNotas;

public class LinhaSimulacao
{
    public required string Data { get; init; }
    public required string Numero { get; init; }
    public required string Emitente { get; init; }
    public required string Valor { get; init; }
    public required string Situacao { get; init; }
    public required IBrush Cor { get; init; }
    public required IBrush Fundo { get; init; }

    public static LinhaSimulacao De(ItemSimulacao i)
    {
        var (cor, fundo, texto) = i.Situacao switch
        {
            var s when s.StartsWith("Cancel") || s.StartsWith("Denegada") => (Cores.Vermelho, Cores.VermelhoClaro, i.Situacao),
            var s when s.StartsWith("Já está") => (Cores.Suave, (IBrush)new SolidColorBrush(Color.Parse("#EEF1F5")), "Já está na pasta"),
            var s when s.StartsWith("XML") => (Cores.Verde, Cores.VerdeClaro, "Pronta para baixar"),
            _ => (Cores.Ambar, Cores.AmbarClaro, "Precisa de liberação"),
        };
        return new LinhaSimulacao
        {
            Data = i.Data, Numero = i.Numero, Emitente = string.IsNullOrWhiteSpace(i.Emitente) ? "—" : i.Emitente,
            Valor = string.IsNullOrEmpty(i.Valor) ? "" : "R$ " + i.Valor, Situacao = texto, Cor = cor, Fundo = fundo,
        };
    }
}

/// <summary>Mostra as notas que a SEFAZ tem para o CNPJ, sem registrar nada e sem salvar arquivos.</summary>
public partial class JanelaSimulacao : Window
{
    private readonly Configuracao? _cfg;
    private readonly CancellationTokenSource _cts = new();

    public JanelaSimulacao() : this(null) { }

    public JanelaSimulacao(Configuracao? cfg)
    {
        InitializeComponent();
        _cfg = cfg;
        BotaoFechar.Click += (_, _) => Close();
        Closing += (_, _) => _cts.Cancel();
        Status(Icones.Atualizar, Cores.Destaque, Cores.DestaqueClaro, "Consultando a SEFAZ…", "Isso pode levar alguns segundos.");
        Rodape.Text = "Mostra as NF-e (modelo 55) emitidas por fornecedores para o CNPJ da empresa. Nada é baixado nem registrado na SEFAZ durante a simulação.";
        if (cfg != null) Opened += async (_, _) => await Rodar(cfg);
    }

    private void Status(Geometry icone, IBrush cor, IBrush fundo, string titulo, string detalhe)
    {
        StatusCirculo.Background = fundo;
        StatusIcone.Content = Icones.Criar(icone, cor, 26, 2.2);
        StatusTitulo.Text = titulo;
        StatusDetalhe.Text = detalhe;
    }

    private async Task Rodar(Configuracao cfg)
    {
        try
        {
            var res = await Task.Run(async () =>
            {
                using var cert = Certificados.Carregar(cfg);
                using var sefaz = new SefazHttp(cfg, cert, Log.Escrever);
                return await Simulacao.RodarAsync(cfg, Estado.Carregar(), sefaz,
                    m => Dispatcher.UIThread.Post(() => StatusDetalhe.Text = m), ct: _cts.Token);
            }, _cts.Token);
            MostrarResultado(res);
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            var msg = e switch { ErroAmigavel or ErroSefaz => e.Message, _ => "Erro inesperado: " + e.Message };
            Log.Escrever("[simulação] ERRO: " + e);
            MostrarErro(msg);
        }
    }

    public void MostrarErro(string msg)
    {
        Progresso.IsVisible = false;
        Status(Icones.Erro, Cores.Vermelho, Cores.VermelhoClaro, "A simulação não funcionou", msg);
        Rodape.Text = "Registro detalhado em: " + Locais.PastaLogs;
    }

    public void MostrarResultado(ResultadoSimulacao res)
    {
        Progresso.IsVisible = false;
        var linhas = res.Itens.Select(LinhaSimulacao.De).ToList();
        Lista.ItemsSource = linhas;
        Tabela.IsVisible = linhas.Count > 0;

        var ja = res.Itens.Count(i => i.Situacao.StartsWith("Já está"));
        var novas = res.Itens.Count - ja - res.Itens.Count(i => i.Situacao.StartsWith("Cancel") || i.Situacao.StartsWith("Denegada"));
        var titulo = res.Itens.Count == 0 ? "Nenhuma NF-e recebida encontrada" : $"{res.Itens.Count} NF-e recebida(s) encontrada(s) na SEFAZ";
        var detalhe = res.ConsultouSefaz ? "Certificado e conexão com a SEFAZ funcionando. " : "";
        if (res.Itens.Count > 0) detalhe += $"{novas} para baixar · {ja} já estão na pasta.";
        if (res.Aviso != null) detalhe += " " + res.Aviso;
        Status(res.ConsultouSefaz ? Icones.Check : Icones.Relogio,
            res.ConsultouSefaz ? Cores.Verde : Cores.Ambar, res.ConsultouSefaz ? Cores.VerdeClaro : Cores.AmbarClaro, titulo, detalhe.Trim());
        Rodape.Text = "Nada foi baixado nem registrado. Ao clicar em \"Buscar notas agora\", essas notas são salvas na pasta sem consultar a SEFAZ de novo. " +
                      "As que precisam de liberação chegam cerca de 1 hora depois.";
    }
}
