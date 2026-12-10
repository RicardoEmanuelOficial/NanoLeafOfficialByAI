using Avalonia.Media.Imaging;

namespace NanoLeaf;

// Imagens do app: cópia/compressão ao importar (ImageStore), limpeza das que não são mais usadas e o cache de
// imagens carregadas em tamanho reduzido (ImageCache).
internal static class ImageStore
{
    /// <summary>Uma operação de arquivo por vez na pasta de imagens (otimização em segundo plano x limpeza).</summary>
    public static readonly object FileGate = new();

    /// <summary>
    /// Apaga da pasta de imagens do app as que não são mais usadas por nenhum cartão, plano de fundo ou perfil.
    /// Só mexe em arquivos dentro da pasta do app (nunca no original que o usuário escolheu) e deixa em paz os
    /// recém-criados, que podem estar no meio de uma importação. Devolve quantos arquivos apagou.
    /// </summary>
    public static int DeleteUnused(IEnumerable<string?> usedPaths, string imagesDir)
    {
        var dir = Path.GetFullPath(imagesDir);
        if (!Directory.Exists(dir)) return 0;

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in usedPaths)
        {
            if (string.IsNullOrEmpty(path)) continue;

            try
            {
                used.Add(Path.GetFullPath(path));
            }
            catch (Exception)
            {
                // caminho inválido: não protege nada
            }
        }

        var deleted = 0;
        lock (FileGate)
        {
            foreach (var file in Directory.EnumerateFiles(dir).ToList())
            {
                try
                {
                    if (file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;

                    var full = Path.GetFullPath(file);
                    if (used.Contains(full)) continue;
                    if (DateTime.UtcNow - File.GetLastWriteTimeUtc(full) < TimeSpan.FromSeconds(30)) continue;

                    File.Delete(full);
                    ImageCache.Forget(full);
                    deleted++;
                }
                catch (Exception)
                {
                    // em uso ou sem permissão: fica para a próxima limpeza
                }
            }
        }

        return deleted;
    }

    /// <summary>
    /// Carrega a imagem já reduzida para "width" pixels de largura: o decodificador reduz direto,
    /// sem nunca montar a foto no tamanho original (uma foto de 12 MP ocupa ~48 MB; reduzida, ~8 MB).
    /// Com keepSmall, arquivos pequenos carregam como são, para não serem ampliados à toa.
    /// </summary>
    public static Bitmap? LoadScaled(string? path, int width, bool keepSmall = true)
    {
        if (string.IsNullOrEmpty(path)) return null;

        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return null;

            using var stream = File.OpenRead(path);
            return keepSmall && info.Length < 300_000
                ? new Bitmap(stream)
                : Bitmap.DecodeToWidth(stream, width);
        }
        catch (Exception)
        {
            return null; // arquivo que não é uma imagem válida
        }
    }

    /// <summary>
    /// Traz a imagem para a pasta do app (uma vez), para o cartão continuar com ela mesmo que o arquivo original
    /// seja movido ou apagado. A cópia já vai comprimida e redimensionada (maxSide = maior lado). Devolve o novo caminho.
    /// imagesDir: outra pasta de imagens (a de um perfil que está sendo criado); o padrão é a do perfil aberto.
    /// </summary>
    public static string Import(string path, int maxSide = ImageOptimizer.PhotoSide, string? imagesDir = null)
    {
        try
        {
            var dir = Path.GetFullPath(imagesDir ?? AppPaths.ImagesDir);
            Directory.CreateDirectory(dir);

            var full = Path.GetFullPath(path);
            if (full.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) return full;

            var name = Guid.NewGuid().ToString("N");

            if (ImageOptimizer.Compress(full, maxSide) is { } compressed)
            {
                var target = Path.Combine(dir, name + compressed.Extension);
                File.WriteAllBytes(target, compressed.Bytes);
                ImageOptimizer.MarkDone(target);
                return target;
            }

            var destination = Path.Combine(dir, name + Path.GetExtension(full));
            File.Copy(full, destination);
            ImageOptimizer.MarkDone(destination);
            return destination;
        }
        catch (Exception)
        {
            return path; // se não der para copiar, usa o original mesmo
        }
    }
}

/// <summary>
/// Guarda só as imagens que estão em uso (a do cartão atual e as vizinhas), em tamanho reduzido, e solta
/// as mais antigas quando passa de um limite de memória. Antes, todas as imagens de todos os cartões
/// eram carregadas inteiras ao abrir o app e nunca saíam da memória.
/// </summary>
internal static class ImageCache
{
    public const int CardWidth = 1920;
    public const int AvatarWidth = 512;

    private const long Budget = 120L * 1024 * 1024; // bytes de pixels

    private sealed record Entry(Bitmap Bitmap, long Bytes);

    private static readonly object Gate = new();
    private static readonly Dictionary<(string Path, int Width), Entry> Items = new();
    private static readonly List<(string Path, int Width)> Order = new(); // do mais antigo ao mais recente
    private static readonly HashSet<string> Missing = new();               // arquivos que não abriram: não tenta de novo
    private static long _bytes;

    public static bool TryGet(string? path, int width, out Bitmap? bitmap)
    {
        bitmap = null;
        if (string.IsNullOrEmpty(path)) return false;

        lock (Gate)
        {
            var key = (path, width);
            if (!Items.TryGetValue(key, out var entry)) return false;

            Touch(key);
            bitmap = entry.Bitmap;
            return true;
        }
    }

    /// <summary>Devolve a imagem do cache ou, se não estiver lá, carrega agora (pode ser chamado fora da thread da interface).</summary>
    public static Bitmap? Get(string? path, int width, bool keepSmall = true)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (TryGet(path, width, out var hit)) return hit;

        lock (Gate)
        {
            if (Missing.Contains(path)) return null;
        }

        var loaded = ImageStore.LoadScaled(path, width, keepSmall);
        if (loaded is null)
        {
            lock (Gate)
            {
                Missing.Add(path);
            }

            return null;
        }

        var key = (path, width);
        lock (Gate)
        {
            if (Items.TryGetValue(key, out var existing)) // outra thread carregou primeiro
            {
                Touch(key);
                return existing.Bitmap;
            }

            var bytes = (long)loaded.PixelSize.Width * loaded.PixelSize.Height * 4;
            Items[key] = new Entry(loaded, bytes);
            Order.Add(key);
            _bytes += bytes;
            Trim();
        }

        return loaded;
    }

    /// <summary>Carrega em segundo plano as imagens que provavelmente serão pedidas a seguir.</summary>
    public static void Prefetch(IEnumerable<string?> paths, int width, bool keepSmall = true)
    {
        var todo = paths
            .Where(p => !string.IsNullOrEmpty(p) && !TryGet(p, width, out _))
            .Select(p => p!)
            .Distinct()
            .ToList();

        if (todo.Count == 0) return;

        _ = Task.Run(() =>
        {
            foreach (var path in todo)
            {
                try
                {
                    Get(path, width, keepSmall);
                }
                catch (Exception)
                {
                    // não conseguiu adiantar: será carregada quando for realmente usada
                }
            }
        });
    }

    /// <summary>Esquece uma imagem (todos os tamanhos) — usado quando o arquivo foi apagado.</summary>
    public static void Forget(string path)
    {
        lock (Gate)
        {
            foreach (var key in Items.Keys.Where(k => string.Equals(k.Path, path, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                if (Items.Remove(key, out var removed)) _bytes -= removed.Bytes;
                Order.Remove(key);
            }

            Missing.RemoveWhere(m => string.Equals(m, path, StringComparison.OrdinalIgnoreCase));
        }
    }

    private static void Touch((string Path, int Width) key)
    {
        Order.Remove(key);
        Order.Add(key);
    }

    // Solta as imagens mais antigas até caber no limite (sempre mantém a mais recente).
    // Elas não são "descartadas" à força: quem ainda estiver mostrando uma continua funcionando, e a
    // memória volta quando ninguém mais a usa.
    private static void Trim()
    {
        while (_bytes > Budget && Order.Count > 1)
        {
            var oldest = Order[0];
            Order.RemoveAt(0);

            if (Items.Remove(oldest, out var removed))
                _bytes -= removed.Bytes;
        }
    }
}
