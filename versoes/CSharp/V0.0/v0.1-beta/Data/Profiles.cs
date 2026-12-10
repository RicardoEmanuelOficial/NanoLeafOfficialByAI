using System.Text.Json;
using System.Text.Json.Serialization;

namespace NanoLeaf;

/// <summary>
/// Um perfil (usuário) do app. Cada perfil tem a própria pasta de dados: abas, cartões, diários, configurações
/// e imagens não se misturam. O que a tela de login precisa saber antes de alguém entrar (nome, foto, senha,
/// estilo da tela) fica aqui, na lista de perfis (profiles.json), e não dentro da pasta do perfil.
/// </summary>
public sealed class ProfileInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>Pasta de dados, relativa à pasta do app. Vazio = a própria pasta do app (o perfil que veio da versão sem perfis).</summary>
    public string Dir { get; set; } = "";

    public string? AvatarPath { get; set; }
    public double AvatarZoom { get; set; } = 1;
    public double AvatarX { get; set; } = 0.5;
    public double AvatarY { get; set; } = 0.5;

    // Senha opcional: só o "hash" é gravado (veja Secrets.cs). A senha de reset serve para "Esqueci a senha".
    public string? PasswordSalt { get; set; }
    public string? PasswordHash { get; set; }
    public string? ResetSalt { get; set; }
    public string? ResetHash { get; set; }

    /// <summary>
    /// Fundo da tela de login quando este perfil está selecionado: "card" (imagem do cartão atual, desfocada — padrão),
    /// "cards" (imagens dos cartões, uma por vez), "app" (o mesmo fundo da tela principal) ou "none" (sem imagem).
    /// </summary>
    public string LoginBackground { get; set; } = LoginBackgrounds.Card;

    public DateTime Created { get; set; } = DateTime.Now;

    [JsonIgnore] public bool HasPassword => !string.IsNullOrEmpty(PasswordHash);
    [JsonIgnore] public bool HasReset => !string.IsNullOrEmpty(ResetHash);
    [JsonIgnore] public string FullDir => Dir.Length == 0 ? AppPaths.RootDir : Path.Combine(AppPaths.RootDir, Dir);
    [JsonIgnore] public string DisplayName => string.IsNullOrWhiteSpace(Name) ? "Sem nome" : Name.Trim();

    [JsonIgnore]
    public ImageFrame AvatarFrame
    {
        get => new ImageFrame { Zoom = AvatarZoom, X = AvatarX, Y = AvatarY }.Sanitized();
        set
        {
            var frame = (value ?? new ImageFrame()).Sanitized();
            AvatarZoom = frame.Zoom;
            AvatarX = frame.X;
            AvatarY = frame.Y;
        }
    }
}

/// <summary>Valores de ProfileInfo.LoginBackground.</summary>
public static class LoginBackgrounds
{
    public const string Card = "card";
    public const string Cards = "cards";
    public const string App = "app";
    public const string None = "none";

    public static string Normalize(string? value) =>
        value is Cards or App or None ? value : Card;
}

/// <summary>Lista de perfis (profiles.json, na pasta do app).</summary>
internal static class ProfileStore
{
    private sealed class FileDto
    {
        public int Version { get; set; } = 1;
        public string? LastProfile { get; set; }
        public List<ProfileInfo> Profiles { get; set; } = new();
    }

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private static readonly object WriteGate = new();

    // Arquivos e pastas de dados de um perfil (usados para apagar o perfil que mora na pasta do app).
    private static readonly string[] ProfileFiles =
    {
        "state.json", "state.json.tmp", "state.json.bak",
        "settings.json", "settings.json.bak",
        "diaries.json", "diaries.json.tmp", "diaries.json.bak",
        "optimized.txt",
    };

    private static readonly string[] ProfileFolders = { "images", "pre-import", "import_pending" };

    public static string FilePath => Path.Combine(AppPaths.RootDir, "profiles.json");

    public static List<ProfileInfo> Profiles { get; private set; } = new();

    /// <summary>Último perfil que entrou (aparece selecionado na tela de login).</summary>
    public static string? LastProfile { get; set; }

    /// <summary>True se a lista existia mas não pôde ser lida (os perfis foram recuperados pelas pastas, sem senhas).</summary>
    public static bool Recovered { get; private set; }

    public static ProfileInfo? Find(string? id) => Profiles.FirstOrDefault(p => p.Id == id);

    /// <summary>
    /// Lê a lista. Na primeira vez depois de atualizar da versão sem perfis, os dados que já existiam viram o primeiro
    /// perfil (com o nome, a foto e a senha de login que já estavam nas configurações), sem mover nenhum arquivo.
    /// </summary>
    public static void Load()
    {
        Recovered = false;

        if (File.Exists(FilePath))
        {
            try
            {
                var dto = JsonSerializer.Deserialize<FileDto>(File.ReadAllText(FilePath), Options);
                if (dto is not null)
                {
                    Profiles = dto.Profiles
                        .Where(p => !string.IsNullOrEmpty(p.Id) && IsSafeDir(p.Dir))
                        .GroupBy(p => p.Id)
                        .Select(g => g.First())
                        .ToList();
                    LastProfile = dto.LastProfile;
                    return;
                }
            }
            catch (Exception)
            {
                // ilegível: tenta recuperar abaixo
            }

            try
            {
                File.Copy(FilePath, FilePath + ".bak", overwrite: true);
            }
            catch (Exception)
            {
                // sem permissão: segue sem a cópia
            }

            Recover();
            return;
        }

        Profiles = new List<ProfileInfo>();
        if (HasLegacyData()) Profiles.Add(FromLegacy());

        LastProfile = Profiles.FirstOrDefault()?.Id;
        if (Profiles.Count > 0) Save();
    }

    // Os dados continuam nas pastas: monta a lista de novo a partir delas (sem as senhas de login, que estavam só na lista).
    private static void Recover()
    {
        Recovered = true;
        Profiles = new List<ProfileInfo>();

        if (HasLegacyData())
        {
            var legacy = FromLegacy();
            legacy.PasswordSalt = legacy.PasswordHash = legacy.ResetSalt = legacy.ResetHash = null;
            Profiles.Add(legacy);
        }

        var root = Path.Combine(AppPaths.RootDir, "profiles");
        if (Directory.Exists(root))
        {
            foreach (var dir in Directory.EnumerateDirectories(root))
            {
                var id = Path.GetFileName(dir);
                if (string.IsNullOrEmpty(id) || Find(id) is not null) continue;

                var settings = AppSettings.LoadFrom(Path.Combine(dir, "settings.json"), out _);
                Profiles.Add(new ProfileInfo
                {
                    Id = id,
                    Dir = Path.Combine("profiles", id),
                    Name = string.IsNullOrWhiteSpace(settings.UserName) ? "Perfil recuperado" : settings.UserName!.Trim(),
                    AvatarPath = AppPaths.ResolveImage(settings.AvatarPath, Path.Combine(dir, "images")),
                    AvatarFrame = settings.AvatarFrame,
                });
            }
        }

        LastProfile = Profiles.FirstOrDefault()?.Id;
        Save();
    }

    private static bool HasLegacyData()
    {
        var root = AppPaths.RootDir;
        return File.Exists(Path.Combine(root, "state.json"))
               || File.Exists(Path.Combine(root, "settings.json"))
               || File.Exists(Path.Combine(root, "diaries.json"))
               || Directory.Exists(Path.Combine(root, "import_pending"));
    }

    private static ProfileInfo FromLegacy()
    {
        var settings = AppSettings.LoadFrom(Path.Combine(AppPaths.RootDir, "settings.json"), out _);

        var profile = new ProfileInfo
        {
            Id = "principal",
            Dir = "",
            Name = string.IsNullOrWhiteSpace(settings.UserName) ? "Perfil" : settings.UserName!.Trim(),
            AvatarPath = settings.AvatarPath,
            AvatarFrame = settings.AvatarFrame,
        };

        // A senha de login da versão 0.01 continua valendo (só se a tela de login estava ligada).
        if (settings.LoginEnabled && !string.IsNullOrEmpty(settings.LoginHash))
        {
            profile.PasswordSalt = settings.LoginSalt;
            profile.PasswordHash = settings.LoginHash;
            profile.ResetSalt = settings.LoginResetSalt;
            profile.ResetHash = settings.LoginResetHash;
        }

        return profile;
    }

    // Só aceita pastas dentro de "profiles/" (ou a pasta do app): um arquivo alterado à mão não aponta para fora.
    private static bool IsSafeDir(string? dir)
    {
        if (string.IsNullOrEmpty(dir)) return true;

        var parts = dir.Split('/', '\\');
        return parts.Length == 2
               && parts[0] == "profiles"
               && parts[1].Length > 0
               && parts[1] != ".."
               && parts[1].IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
    }

    /// <summary>Grava a lista (atômico). Devolve false se não conseguiu.</summary>
    public static bool Save()
    {
        var json = JsonSerializer.Serialize(new FileDto { LastProfile = LastProfile, Profiles = Profiles }, Options);

        lock (WriteGate)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.RootDir);

                var temp = FilePath + ".tmp";
                File.WriteAllText(temp, json);
                File.Move(temp, FilePath, overwrite: true);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <summary>Cria a pasta e o registro de um perfil novo (ainda não grava a lista).</summary>
    public static ProfileInfo Create(string name)
    {
        var id = Guid.NewGuid().ToString("N");
        var profile = new ProfileInfo
        {
            Id = id,
            Name = name.Trim(),
            Dir = Path.Combine("profiles", id),
            Created = DateTime.Now,
        };

        Directory.CreateDirectory(Path.Combine(profile.FullDir, "images"));
        return profile;
    }

    /// <summary>Tira o perfil da lista (e grava). Os arquivos são apagados à parte, com DeleteFiles.</summary>
    public static void Remove(ProfileInfo profile)
    {
        Profiles.RemoveAll(p => p.Id == profile.Id);
        if (LastProfile == profile.Id) LastProfile = Profiles.FirstOrDefault()?.Id;
        Save();
    }

    /// <summary>
    /// Apaga os dados de um perfil. O perfil da pasta do app perde só os próprios arquivos (a lista de perfis,
    /// as fontes e as pastas dos outros perfis ficam).
    /// </summary>
    public static void DeleteFiles(ProfileInfo profile)
    {
        try
        {
            if (profile.Dir.Length > 0)
            {
                if (Directory.Exists(profile.FullDir)) Directory.Delete(profile.FullDir, recursive: true);
                return;
            }

            foreach (var name in ProfileFiles)
            {
                var file = Path.Combine(AppPaths.RootDir, name);
                if (File.Exists(file)) File.Delete(file);
            }

            foreach (var name in ProfileFolders)
            {
                var dir = Path.Combine(AppPaths.RootDir, name);
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            }
        }
        catch (Exception)
        {
            // em uso ou sem permissão: o perfil já saiu da lista; o que sobrou fica na pasta
        }
    }
}
