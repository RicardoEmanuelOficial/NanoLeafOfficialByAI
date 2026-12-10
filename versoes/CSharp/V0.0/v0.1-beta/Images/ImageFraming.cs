using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace NanoLeaf;

/// <summary>Monta o pincel que mostra só a parte escolhida da imagem (posição + zoom).</summary>
internal static class ImageFraming
{
    /// <summary>Proporção (largura / altura) do cartão no carrossel, usada para enquadrar a imagem do cartão.</summary>
    public const double CardAspect = 2.6;

    /// <summary>Tamanho da parte visível, como fração da imagem (largura, altura), para uma área de proporção "aspect".</summary>
    public static (double W, double H) Visible(Bitmap image, ImageFrame frame, double aspect)
    {
        var imageAspect = (double)image.PixelSize.Width / Math.Max(1, image.PixelSize.Height);

        // Com zoom 1 a imagem cobre a área inteira (como "preencher"): a dimensão que sobra é cortada.
        double w, h;
        if (imageAspect > aspect)
        {
            h = 1;
            w = aspect / imageAspect;
        }
        else
        {
            w = 1;
            h = imageAspect / aspect;
        }

        var zoom = Math.Clamp(frame.Zoom, 1, ImageFrame.MaxZoom);
        return (w / zoom, h / zoom);
    }

    /// <summary>Mantém o centro dentro dos limites que ainda deixam a parte visível toda dentro da imagem.</summary>
    public static void Normalize(Bitmap image, ImageFrame frame, double aspect)
    {
        frame.Zoom = Math.Clamp(frame.Zoom, 1, ImageFrame.MaxZoom);

        var (w, h) = Visible(image, frame, aspect);
        frame.X = Math.Clamp(frame.X, w / 2, 1 - w / 2);
        frame.Y = Math.Clamp(frame.Y, h / 2, 1 - h / 2);
    }

    public static ImageBrush Brush(Bitmap image, ImageFrame? frame, double aspect)
    {
        var f = (frame ?? new ImageFrame()).Clone();
        Normalize(image, f, aspect);

        var (w, h) = Visible(image, f, aspect);
        var x = Math.Clamp(f.X - w / 2, 0, 1 - w);
        var y = Math.Clamp(f.Y - h / 2, 0, 1 - h);

        return new ImageBrush
        {
            Source = image,
            Stretch = Stretch.UniformToFill,
            SourceRect = new RelativeRect(x, y, w, h, RelativeUnit.Relative),
        };
    }
}
