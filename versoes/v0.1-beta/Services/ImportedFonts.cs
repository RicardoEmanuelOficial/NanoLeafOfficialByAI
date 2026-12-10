using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Avalonia.Platform;

namespace NanoLeaf;

/// <summary>
/// Fontes importadas pelo usuário (.ttf/.otf), guardadas na pasta "fonts" do app e válidas para todos os perfis.
/// O Avalonia só carrega fontes de recursos embutidos ou do sistema, então esta coleção lê os arquivos da pasta
/// e se registra no FontManager com a chave "fonts:NanoLeafImported". Uma fonte importada é usada pelo nome
/// "fonts:NanoLeafImported#Nome da família" (veja FamilyFor).
/// Baseado na EmbeddedFontCollection do Avalonia 11.2.
/// </summary>
internal sealed class ImportedFontCollection : FontCollectionBase
{
    public const string KeyText = "fonts:NanoLeafImported";

    public static ImportedFontCollection Instance { get; } = new();

    private static readonly string[] Extensions = { ".ttf", ".otf" };
    private const long MaxFontBytes = 40L * 1024 * 1024;

    private readonly Uri _key = new(KeyText, UriKind.Absolute);
    private readonly List<FontFamily> _families = new();
    private readonly object _gate = new();
    private IFontManagerImpl? _fontManager;

    public override Uri Key => _key;

    public override int Count
    {
        get
        {
            lock (_gate) return _families.Count;
        }
    }

    public override FontFamily this[int index]
    {
        get
        {
            lock (_gate) return _families[index];
        }
    }

    /// <summary>Nomes das famílias importadas, em ordem alfabética.</summary>
    public IReadOnlyList<string> FamilyNames
    {
        get
        {
            lock (_gate)
            {
                return _families
                    .Select(f => f.Name)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
            }
        }
    }

    /// <summary>Valor guardado nas configurações para uma família importada.</summary>
    public static string FamilyFor(string familyName) => KeyText + "#" + familyName;

    public static bool IsImported(string? value) =>
        value is not null && value.StartsWith(KeyText + "#", StringComparison.Ordinal);

    public override void Initialize(IFontManagerImpl fontManager)
    {
        _fontManager = fontManager;

        try
        {
            var dir = AppPaths.FontsDir;
            if (!Directory.Exists(dir)) return;

            foreach (var file in Directory.EnumerateFiles(dir))
            {
                if (Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                    TryLoad(file, out _);
            }
        }
        catch (Exception)
        {
            // pasta ilegível: fica sem fontes importadas
        }
    }

    /// <summary>
    /// Copia o arquivo de fonte para a pasta do app e carrega. Devolve o nome da família ou null (com o motivo).
    /// </summary>
    public string? Import(string source, out string? problem)
    {
        problem = null;

        if (_fontManager is null)
        {
            problem = "O gerenciador de fontes ainda não está pronto.";
            return null;
        }

        var ext = Path.GetExtension(source).ToLowerInvariant();
        if (!Extensions.Contains(ext))
        {
            problem = "Escolha um arquivo .ttf ou .otf.";
            return null;
        }

        try
        {
            var info = new FileInfo(source);
            if (!info.Exists || info.Length == 0 || info.Length > MaxFontBytes)
            {
                problem = "Arquivo de fonte vazio ou grande demais.";
                return null;
            }

            // Confere antes de copiar: um arquivo que não é fonte não entra na pasta.
            var bytes = File.ReadAllBytes(source);
            if (!TryCreate(_fontManager, new MemoryStream(bytes, writable: false), out var probe))
            {
                problem = "Esse arquivo não é uma fonte que o app consiga ler.";
                return null;
            }

            var family = probe.FamilyName;
            var probeKey = KeyFor(probe);
            probe.Dispose();

            if (!IsUsableName(family))
            {
                problem = "O nome dessa fonte tem caracteres que o app não aceita (como “,” ou “#”).";
                return null;
            }

            lock (_gate)
            {
                if (_glyphTypefaceCache.TryGetValue(family, out var styles)
                    && styles.ContainsKey(probeKey))
                {
                    return family; // já importada (mesmo estilo): só seleciona
                }
            }

            Directory.CreateDirectory(AppPaths.FontsDir);
            var target = Path.Combine(AppPaths.FontsDir, Guid.NewGuid().ToString("N") + ext);
            File.WriteAllBytes(target, bytes);

            if (TryLoad(target, out var loaded) && loaded is not null) return loaded;

            problem = "Não foi possível carregar a fonte.";
            return null;
        }
        catch (Exception ex)
        {
            problem = "Não foi possível importar a fonte: " + ex.Message;
            return null;
        }
    }

    // O método do Avalonia que cria uma fonte a partir de um arquivo (IFontManagerImpl.TryCreateGlyphTypeface(Stream, ...))
    // existe e é usado pelo próprio Avalonia, mas fica escondido no pacote usado para compilar (API "privada").
    // Por isso é chamado por reflexão: se um dia ele mudar, a importação só deixa de funcionar, sem derrubar o app.
    private static readonly MethodInfo? CreateFromStream = typeof(IFontManagerImpl).GetMethod(
        "TryCreateGlyphTypeface",
        new[] { typeof(Stream), typeof(FontSimulations), typeof(IGlyphTypeface).MakeByRefType() });

    private static bool TryCreate(IFontManagerImpl fontManager, Stream stream, [NotNullWhen(true)] out IGlyphTypeface? typeface)
    {
        typeface = null;
        if (CreateFromStream is null) return false;

        try
        {
            var args = new object?[] { stream, FontSimulations.None, null };
            if (CreateFromStream.Invoke(fontManager, args) is true && args[2] is IGlyphTypeface created)
            {
                typeface = created;
                return true;
            }
        }
        catch (Exception)
        {
            // não é uma fonte válida
        }

        return false;
    }

    private static FontCollectionKey KeyFor(IGlyphTypeface typeface) =>
        new(typeface.Style, typeface.Weight, typeface.Stretch);

    private static bool IsUsableName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.IndexOfAny(new[] { ',', '#' }) < 0;

    private bool TryLoad(string file, out string? family)
    {
        family = null;
        if (_fontManager is null) return false;

        try
        {
            // O fluxo fica aberto enquanto a fonte for usada (o Skia pode ler dele depois).
            var stream = new MemoryStream(File.ReadAllBytes(file), writable: false);
            if (!TryCreate(_fontManager, stream, out var typeface)) return false;

            if (!IsUsableName(typeface.FamilyName))
            {
                typeface.Dispose();
                return false;
            }

            family = typeface.FamilyName;
            Add(typeface);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void Add(IGlyphTypeface typeface)
    {
        lock (_gate)
        {
            var styles = _glyphTypefaceCache.GetOrAdd(typeface.FamilyName, name =>
            {
                _families.Add(new FontFamily(_key, name));
                return new ConcurrentDictionary<FontCollectionKey, IGlyphTypeface?>();
            });

            if (!styles.TryAdd(KeyFor(typeface), typeface))
                typeface.Dispose(); // o mesmo estilo já estava carregado
        }
    }

    public override bool TryGetGlyphTypeface(string familyName, FontStyle style, FontWeight weight, FontStretch stretch,
        [NotNullWhen(true)] out IGlyphTypeface? glyphTypeface)
    {
        glyphTypeface = null;

        ConcurrentDictionary<FontCollectionKey, IGlyphTypeface?>? styles = null;
        foreach (var pair in _glyphTypefaceCache)
        {
            if (string.Equals(pair.Key, familyName, StringComparison.OrdinalIgnoreCase))
            {
                styles = pair.Value;
                break;
            }
        }

        if (styles is null || styles.IsEmpty) return false;

        if (styles.TryGetValue(new FontCollectionKey(style, weight, stretch), out glyphTypeface) && glyphTypeface is not null)
            return true;

        // O estilo pedido não foi importado: usa o mais parecido (mesmo estilo e peso mais próximo; senão, qualquer um).
        glyphTypeface = styles.Values
            .OfType<IGlyphTypeface>()
            .OrderBy(t => t.Style == style ? 0 : 1)
            .ThenBy(t => Math.Abs((int)t.Weight - (int)weight))
            .ThenBy(t => Math.Abs((int)t.Stretch - (int)stretch))
            .FirstOrDefault();

        return glyphTypeface is not null;
    }

    public override IEnumerator<FontFamily> GetEnumerator()
    {
        List<FontFamily> copy;
        lock (_gate) copy = _families.ToList();
        return copy.GetEnumerator();
    }
}
