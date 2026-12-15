using Avalonia;
using Avalonia.Controls;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Layout;
using Avalonia.Media;

namespace BaixaNotas;

/// <summary>Ícones em traço (24x24), no estilo dos ícones do Windows 11.</summary>
public static class Icones
{
    public static readonly Geometry Check = Geometry.Parse("M 50 125 L 100 175 L 190 70");
    public static readonly Geometry Relogio = Geometry.Parse("M 120 30 C 169.7 30 210 70.3 210 120 C 210 169.7 169.7 210 120 210 C 70.3 210 30 169.7 30 120 C 30 70.3 70.3 30 120 30 Z M 120 70 V 120 L 155 140");
    public static readonly Geometry Alerta = Geometry.Parse("M 120 35 L 215 200 H 25 Z M 120 95 V 140 M 120 170 V 172");
    public static readonly Geometry Erro = Geometry.Parse("M 120 30 C 169.7 30 210 70.3 210 120 C 210 169.7 169.7 210 120 210 C 70.3 210 30 169.7 30 120 C 30 70.3 70.3 30 120 30 Z M 90 90 L 150 150 M 150 90 L 90 150");
    public static readonly Geometry Atualizar = Geometry.Parse("M 200 120 A 80 80 0 1 1 176.6 63.4 M 200 40 V 85 H 155");
    public static readonly Geometry Documento = Geometry.Parse("M 70 30 H 140 L 190 80 V 210 H 70 Z M 140 30 V 80 H 190 M 100 130 H 160 M 100 170 H 160");
    public static readonly Geometry Pasta = Geometry.Parse("M 30 70 V 185 A 15 15 0 0 0 45 200 H 195 A 15 15 0 0 0 210 185 V 95 A 15 15 0 0 0 195 80 H 120 L 100 55 H 45 A 15 15 0 0 0 30 70 Z");
    public static readonly Geometry Engrenagem = Geometry.Parse("M 120 90 C 136.6 90 150 103.4 150 120 C 150 136.6 136.6 150 120 150 C 103.4 150 90 136.6 90 120 C 90 103.4 103.4 90 120 90 Z M 120 25 V 50 M 120 190 V 215 M 25 120 H 50 M 190 120 H 215 M 53 53 L 71 71 M 169 169 L 187 187 M 53 187 L 71 169 M 169 71 L 187 53");
    public static readonly Geometry Baixar = Geometry.Parse("M 120 40 V 150 M 70 105 L 120 155 L 170 105 M 50 200 H 190");
    public static readonly Geometry Escudo = Geometry.Parse("M 120 30 L 195 60 V 115 C 195 160 165 195 120 210 C 75 195 45 160 45 115 V 60 Z M 88 120 L 110 142 L 154 98");
    public static readonly Geometry Lupa = Geometry.Parse("M 105 40 C 140.9 40 170 69.1 170 105 C 170 140.9 140.9 170 105 170 C 69.1 170 40 140.9 40 105 C 40 69.1 69.1 40 105 40 Z M 153 153 L 200 200");

    public static Path Criar(Geometry g, IBrush cor, double tamanho = 20, double espessura = 2) => new()
    {
        Data = g,
        Stroke = cor,
        StrokeThickness = espessura,
        StrokeLineCap = PenLineCap.Round,
        StrokeJoin = PenLineJoin.Round,
        Stretch = Stretch.Uniform,
        Width = tamanho,
        Height = tamanho,
        Margin = new Thickness(espessura), // o traço passa da borda da geometria; sem isso o contêiner corta
    };
}

public static class Cores
{
    private static IBrush R(string chave) => (IBrush)Application.Current!.FindResource(chave)!;
    public static IBrush Texto => R("Texto");
    public static IBrush Suave => R("TextoSuave");
    public static IBrush Destaque => R("Destaque");
    public static IBrush DestaqueClaro => R("DestaqueClaro");
    public static IBrush Verde => R("Verde");
    public static IBrush VerdeClaro => R("VerdeClaro");
    public static IBrush Ambar => R("Ambar");
    public static IBrush AmbarClaro => R("AmbarClaro");
    public static IBrush Vermelho => R("Vermelho");
    public static IBrush VermelhoClaro => R("VermelhoClaro");
}

public enum TipoDialogo { Info, Sucesso, Aviso, Erro, Pergunta }

/// <summary>Caixa de mensagem no mesmo visual do programa.</summary>
public static class Dialogo
{
    public static Window Janela(string titulo, string texto, TipoDialogo tipo, string botaoOk = "OK", string? botaoCancelar = null)
    {
        var (icone, cor, fundo) = tipo switch
        {
            TipoDialogo.Sucesso => (Icones.Check, Cores.Verde, Cores.VerdeClaro),
            TipoDialogo.Aviso => (Icones.Alerta, Cores.Ambar, Cores.AmbarClaro),
            TipoDialogo.Erro => (Icones.Erro, Cores.Vermelho, Cores.VermelhoClaro),
            _ => (Icones.Documento, Cores.Destaque, Cores.DestaqueClaro),
        };
        var janela = new Window
        {
            Title = titulo,
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };
        var ok = new Button { Content = botaoOk, Classes = { "principal" }, IsDefault = true, MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center };
        ok.Click += (_, _) => janela.Close(true);
        var botoes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right };
        if (botaoCancelar != null)
        {
            var cancelar = new Button { Content = botaoCancelar, Classes = { "secundario" }, IsCancel = true, MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center };
            cancelar.Click += (_, _) => janela.Close(false);
            botoes.Children.Add(cancelar);
        }
        botoes.Children.Add(ok);

        var grade = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(24, 24, 24, 20) };
        var circulo = new Border
        {
            Width = 44, Height = 44, CornerRadius = new CornerRadius(22), Background = fundo,
            VerticalAlignment = VerticalAlignment.Top, Child = Icones.Criar(icone, cor, 22),
        };
        var textos = new StackPanel { Spacing = 6, Margin = new Thickness(16, 2, 0, 0) };
        textos.Children.Add(new TextBlock { Text = titulo, Classes = { "secao" }, TextWrapping = TextWrapping.Wrap });
        textos.Children.Add(new TextBlock { Text = texto, Classes = { "suave" }, TextWrapping = TextWrapping.Wrap, LineHeight = 20 });
        Grid.SetColumn(textos, 1);
        grade.Children.Add(circulo);
        grade.Children.Add(textos);

        var rodape = new Border { Background = Brushes.White, Padding = new Thickness(24, 14), Child = botoes, BorderBrush = (IBrush)Application.Current!.FindResource("Borda")!, BorderThickness = new Thickness(0, 1, 0, 0) };
        var dock = new DockPanel();
        DockPanel.SetDock(rodape, Dock.Bottom);
        dock.Children.Add(rodape);
        dock.Children.Add(grade);
        janela.Content = dock;
        return janela;
    }

    public static async Task<bool> Mostrar(Window dono, string titulo, string texto, TipoDialogo tipo, string botaoOk = "OK", string? botaoCancelar = null)
    {
        var j = Janela(titulo, texto, tipo, botaoOk, botaoCancelar);
        return await j.ShowDialog<bool>(dono);
    }
}
