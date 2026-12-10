namespace NanoLeaf;

/// <summary>Pastas e arquivos do app, na pasta de dados do usuário.</summary>
internal static class AppPaths
{
    /// <summary>Pasta do app: lista de perfis (profiles.json), fontes e sons importados e a trava de janela única.</summary>
    public static string RootDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "NanoLeaf");

    /// <summary>
    /// Pasta de dados do perfil que está aberto. Cada perfil tem a sua (profiles/&lt;id&gt;); o primeiro perfil, vindo
    /// das versões sem perfis, continua usando a pasta do app. Só muda quando alguém entra num perfil.
    /// </summary>
    public static string DataDir { get; private set; } = RootDir;

    public static string ImagesDir => Path.Combine(DataDir, "images");
    public static string StateFile => Path.Combine(DataDir, "state.json");
    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string FontsDir => Path.Combine(RootDir, "fonts");

    /// <summary>Sons dos relógios: os importados (valem para todos os perfis) e, em "builtin", os prontos gerados pelo app.</summary>
    public static string SoundsDir => Path.Combine(RootDir, "sounds");

    public static void UseProfile(ProfileInfo profile) => DataDir = profile.FullDir;

    /// <summary>
    /// Caminho de imagem salvo num arquivo de dados: se a pasta de imagens deste perfil tem um arquivo com o mesmo nome
    /// (um backup importado de outro perfil ou de outro computador), usa esse. Os nomes são aleatórios (GUID), então
    /// não há confusão entre imagens diferentes.
    /// </summary>
    public static string? ResolveImage(string? path, string? imagesDir = null)
    {
        if (string.IsNullOrEmpty(path)) return path;

        try
        {
            var local = Path.Combine(imagesDir ?? ImagesDir, Path.GetFileName(path));
            if (!string.Equals(Path.GetFullPath(local), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)
                && File.Exists(local))
                return local;
        }
        catch (Exception)
        {
            // caminho inválido: fica como está
        }

        return path;
    }
}
