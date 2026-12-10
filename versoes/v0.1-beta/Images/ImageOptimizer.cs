using SkiaSharp;

namespace NanoLeaf;

/// <summary>
/// Compressão das imagens do app: redução para um tamanho útil (nunca vai ser exibida maior que uma tela) e
/// recodificação em JPEG de qualidade 85 — visualmente igual ao original, mas bem menor em disco e mais rápida
/// de decodificar. Imagens com transparência continuam em PNG. Se o resultado não compensar, o original é mantido.
/// </summary>
internal static class ImageOptimizer
{
    public const int PhotoSide = 2560;   // maior lado para imagens de cartão e fundo (acima de uma tela 1440p)
    public const int AvatarSide = 1024;  // maior lado para a foto do perfil

    private const int JpegQuality = 85;
    private const long SmallFile = 200_000;  // abaixo disso e sem precisar reduzir, não vale mexer
    private const double MinGain = 0.92;     // só troca o original se o novo tiver, no máximo, 92% do tamanho

    private static readonly object ListGate = new();

    private static string ListFile => Path.Combine(AppPaths.DataDir, "optimized.txt");

    /// <summary>Comprime a imagem. Devolve os bytes novos e a extensão, ou null se o original deve ser mantido.</summary>
    public static (byte[] Bytes, string Extension)? Compress(string path, int maxSide)
    {
        var owned = new List<SKBitmap>();
        try
        {
            var original = new FileInfo(path).Length;

            using var codec = SKCodec.Create(path);
            if (codec is null) return null;

            if (codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png
                or SKEncodedImageFormat.Webp or SKEncodedImageFormat.Bmp))
                return null; // GIF e outros formatos: mantém como estão

            if (codec.FrameCount > 1) return null; // animação

            var info = codec.Info;
            var needsResize = Math.Max(info.Width, info.Height) > maxSide;
            if (!needsResize && original < SmallFile) return null;

            var origin = codec.EncodedOrigin;

            var decoded = SKBitmap.Decode(codec);
            if (decoded is null) return null;
            owned.Add(decoded);

            var work = decoded;
            if (work.ColorType is not (SKColorType.Rgba8888 or SKColorType.Bgra8888))
            {
                var converted = work.Copy(SKColorType.Bgra8888);
                if (converted is null) return null;
                owned.Add(converted);
                work = converted;
            }

            // Grava a orientação (EXIF) nos próprios pixels, já que o arquivo novo não leva os metadados.
            work = Orient(work, origin, owned);

            var longest = Math.Max(work.Width, work.Height);
            if (longest > maxSide)
            {
                var factor = (double)maxSide / longest;
                var target = new SKImageInfo(
                    Math.Max(1, (int)Math.Round(work.Width * factor)),
                    Math.Max(1, (int)Math.Round(work.Height * factor)),
                    work.ColorType, work.AlphaType);

                var resized = work.Resize(target, SKFilterQuality.High);
                if (resized is null) return null;
                owned.Add(resized);
                work = resized;
            }

            var alpha = work.AlphaType != SKAlphaType.Opaque && HasTransparency(work);

            using var image = SKImage.FromBitmap(work);
            using var data = alpha
                ? image.Encode(SKEncodedImageFormat.Png, 100)
                : image.Encode(SKEncodedImageFormat.Jpeg, JpegQuality);
            if (data is null) return null;

            if (data.Size > original * MinGain) return null;

            return (data.ToArray(), alpha ? ".png" : ".jpg");
        }
        catch (Exception)
        {
            return null; // qualquer problema: o original continua valendo
        }
        finally
        {
            foreach (var bitmap in owned) bitmap.Dispose();
        }
    }

    private static bool HasTransparency(SKBitmap bitmap)
    {
        var pixels = bitmap.GetPixelSpan(); // 4 bytes por pixel; o alfa é o último nos dois formatos
        for (var i = 3; i < pixels.Length; i += 4)
            if (pixels[i] != 255) return true;

        return false;
    }

    // Gira/espelha os pixels conforme a orientação EXIF (a matriz leva cada ponto da origem ao destino).
    private static SKBitmap Orient(SKBitmap source, SKEncodedOrigin origin, List<SKBitmap> owned)
    {
        if (origin is SKEncodedOrigin.TopLeft) return source;

        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;

        var w = swap ? source.Height : source.Width;
        var h = swap ? source.Width : source.Height;

        SKMatrix M(float sx, float kx, float tx, float ky, float sy, float ty) =>
            new() { ScaleX = sx, SkewX = kx, TransX = tx, SkewY = ky, ScaleY = sy, TransY = ty, Persp2 = 1 };

        var matrix = origin switch
        {
            SKEncodedOrigin.TopRight => M(-1, 0, w, 0, 1, 0),
            SKEncodedOrigin.BottomRight => M(-1, 0, w, 0, -1, h),
            SKEncodedOrigin.BottomLeft => M(1, 0, 0, 0, -1, h),
            SKEncodedOrigin.LeftTop => M(0, 1, 0, 1, 0, 0),
            SKEncodedOrigin.RightTop => M(0, -1, w, 1, 0, 0),
            SKEncodedOrigin.RightBottom => M(0, -1, w, -1, 0, h),
            SKEncodedOrigin.LeftBottom => M(0, 1, 0, -1, 0, h),
            _ => (SKMatrix?)null,
        };

        if (matrix is null) return source;

        var result = new SKBitmap(w, h, source.ColorType, source.AlphaType);
        owned.Add(result);

        using var canvas = new SKCanvas(result);
        canvas.Clear(SKColors.Transparent);
        canvas.SetMatrix(matrix.Value);
        canvas.DrawBitmap(source, 0, 0);
        return result;
    }

    // ---------- Biblioteca de imagens do app ----------

    /// <summary>Marca uma imagem da pasta do app como já otimizada (não será analisada de novo).</summary>
    public static void MarkDone(string path)
    {
        try
        {
            lock (ListGate)
            {
                // A lista fica na pasta do perfil dono da imagem (a pasta acima de images/), que pode não ser o perfil aberto.
                var images = Path.GetDirectoryName(Path.GetFullPath(path));
                var owner = images is null ? null : Path.GetDirectoryName(images);
                var list = owner is null ? ListFile : Path.Combine(owner, "optimized.txt");
                File.AppendAllText(list, Path.GetFileName(path) + Environment.NewLine);
            }
        }
        catch (Exception)
        {
            // sem a lista, a imagem só é conferida de novo na próxima abertura
        }
    }

    /// <summary>
    /// Otimiza, uma única vez, as imagens que já estavam na pasta do app (de antes da compressão existir).
    /// Troca o conteúdo do arquivo mantendo o mesmo nome, então nenhum cartão precisa mudar de caminho.
    /// Roda em segundo plano, uma imagem por vez.
    /// </summary>
    public static void OptimizeLibrary()
    {
        try
        {
            var dir = AppPaths.ImagesDir;
            if (!Directory.Exists(dir)) return;

            HashSet<string> done;
            lock (ListGate)
            {
                done = File.Exists(ListFile)
                    ? new HashSet<string>(File.ReadAllLines(ListFile), StringComparer.OrdinalIgnoreCase)
                    : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }

            foreach (var file in Directory.EnumerateFiles(dir).ToList())
            {
                var name = Path.GetFileName(file);
                if (done.Contains(name) || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;

                var temp = file + ".tmp";
                try
                {
                    lock (ImageStore.FileGate)
                    {
                        if (!File.Exists(file)) continue; // foi apagada (não era mais usada)

                        var result = Compress(file, PhotoSide);
                        if (result is { } r)
                        {
                            File.WriteAllBytes(temp, r.Bytes);
                            File.Move(temp, file, true);
                        }
                    }

                    MarkDone(file);
                }
                catch (IOException)
                {
                    TryDelete(temp); // arquivo em uso agora: tenta de novo na próxima abertura
                }
                catch (Exception)
                {
                    TryDelete(temp);
                    MarkDone(file);
                }

                Thread.Sleep(60); // deixa o processador respirar entre uma imagem e outra
            }
        }
        catch (Exception)
        {
            // otimização é só um bônus: nunca atrapalha o app
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (Exception) { }
    }
}
