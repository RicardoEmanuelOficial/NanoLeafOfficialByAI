using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using ShapePath = Avalonia.Controls.Shapes.Path;

namespace NanoLeaf;

internal static class Ui
{
    /// <summary>
    /// Escuta teclas antes do TextBox (fase "tunnel"), para podermos tratar Enter, Backspace,
    /// setas etc. sem o campo consumir a tecla primeiro.
    /// </summary>
    public static void Hook(Control control, Action<KeyEventArgs> handler) =>
        control.AddHandler(
            InputElement.KeyDownEvent,
            (object? _, KeyEventArgs e) => handler(e),
            RoutingStrategies.Tunnel | RoutingStrategies.Bubble);

    /// <summary>Avisa sempre que o texto do campo muda.</summary>
    public static void OnText(TextBox box, Action<string> changed) =>
        box.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
                changed(box.Text ?? string.Empty);
        };

    /// <summary>
    /// Seta (chevron) desenhada com linhas arredondadas, usada nos botões de navegação.
    /// Fica numa área quadrada com a seta exatamente no centro (antes ela ficava um pouco deslocada para a esquerda).
    /// </summary>
    public static Canvas Chevron(bool left, double size, double thickness, string color = "#FFFFFF")
    {
        // Desenhada numa grade de 24 × 24: a caixa da seta (8 × 16) é centrada em (12, 12).
        var k = size / 24;
        string P(double x, double y) => FormattableString.Invariant($"{x * k:0.###},{y * k:0.###}");

        var data = left
            ? $"M {P(16, 4)} L {P(8, 12)} L {P(16, 20)}"
            : $"M {P(8, 4)} L {P(16, 12)} L {P(8, 20)}";

        var canvas = new Canvas { Width = size, Height = size };
        canvas.Children.Add(new ShapePath
        {
            Data = Geometry.Parse(data),
            Stroke = Brush.Parse(color),
            StrokeThickness = thickness,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
        });
        return canvas;
    }

    /// <summary>Lupa de pesquisa desenhada com linhas arredondadas (caixa 16 × 16 centrada numa grade de 24 × 24).</summary>
    public static Canvas Magnifier(double size, double thickness, string color = "#E8E6E1")
    {
        var k = size / 24;
        var stroke = Brush.Parse(color);
        var canvas = new Canvas { Width = size, Height = size };

        var lens = new Avalonia.Controls.Shapes.Ellipse
        {
            Width = 12 * k,
            Height = 12 * k,
            Stroke = stroke,
            StrokeThickness = thickness,
        };
        Canvas.SetLeft(lens, 4 * k);
        Canvas.SetTop(lens, 4 * k);
        canvas.Children.Add(lens);

        canvas.Children.Add(new ShapePath
        {
            Data = Geometry.Parse(FormattableString.Invariant($"M {14.8 * k:0.###},{14.8 * k:0.###} L {20 * k:0.###},{20 * k:0.###}")),
            Stroke = stroke,
            StrokeThickness = thickness,
            StrokeLineCap = PenLineCap.Round,
        });

        return canvas;
    }

    /// <summary>Cadeado (ícone cheio) para marcar diários com senha.</summary>
    public static ShapePath LockIcon(double size, string color = "#E8B993") => new()
    {
        Width = size,
        Height = size,
        Stretch = Stretch.Uniform,
        Fill = Brush.Parse(color),
        Data = Geometry.Parse("M18,8h-1V6c0-2.76-2.24-5-5-5S7,3.24,7,6v2H6c-1.1,0-2,0.9-2,2v10c0,1.1,0.9,2,2,2h12c1.1,0,2-0.9,2-2V10C20,8.9,19.1,8,18,8z M12,17c-1.1,0-2-0.9-2-2s0.9-2,2-2s2,0.9,2,2S13.1,17,12,17z M15.1,8H8.9V6c0-1.71,1.39-3.1,3.1-3.1s3.1,1.39,3.1,3.1V8z"),
    };

    /// <summary>Sinal de "+" com pontas arredondadas, centrado numa grade quadrada.</summary>
    public static Canvas Plus(double size, double thickness, string color = "#FFFFFF")
    {
        var k = size / 24;
        string P(double x, double y) => FormattableString.Invariant($"{x * k:0.###},{y * k:0.###}");

        var canvas = new Canvas { Width = size, Height = size };
        canvas.Children.Add(new ShapePath
        {
            Data = Geometry.Parse($"M {P(12, 4)} L {P(12, 20)} M {P(4, 12)} L {P(20, 12)}"),
            Stroke = Brush.Parse(color),
            StrokeThickness = thickness,
            StrokeLineCap = PenLineCap.Round,
        });
        return canvas;
    }

    /// <summary>Olho riscado (ícone cheio) para diários ocultos.</summary>
    public static ShapePath EyeOffIcon(double size, string color = "#55605B") => new()
    {
        Width = size,
        Height = size,
        Stretch = Stretch.Uniform,
        Fill = Brush.Parse(color),
        Data = Geometry.Parse("M12,7c2.76,0,5,2.24,5,5c0,0.65-0.13,1.26-0.36,1.83l2.92,2.92c1.51-1.26,2.7-2.89,3.43-4.75c-1.73-4.39-6-7.5-11-7.5c-1.4,0-2.74,0.25-3.98,0.7l2.16,2.16C10.74,7.13,11.35,7,12,7z M2,4.27l2.28,2.28l0.46,0.46C3.08,8.3,1.78,10.02,1,12c1.73,4.39,6,7.5,11,7.5c1.55,0,3.03-0.3,4.38-0.84l0.42,0.42L19.73,22L21,20.73L3.27,3L2,4.27z M7.53,9.8l1.55,1.55C9.03,11.56,9,11.78,9,12c0,1.66,1.34,3,3,3c0.22,0,0.44-0.03,0.65-0.08l1.55,1.55c-0.67,0.33-1.41,0.53-2.2,0.53c-2.76,0-5-2.24-5-5C7,11.21,7.2,10.47,7.53,9.8z M11.84,9.02l3.15,3.15l0.02-0.16c0-1.66-1.34-3-3-3L11.84,9.02z"),
    };
}
