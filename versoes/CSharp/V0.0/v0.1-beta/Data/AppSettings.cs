using System.Text.Json;
using System.Text.Json.Serialization;

namespace NanoLeaf;

/// <summary>Configurações do app, salvas em um JSON na pasta de dados do usuário.</summary>
public sealed class AppSettings
{
    // Aparência
    public string? BackgroundImagePath { get; set; }
    public bool UseCardImageAsBackground { get; set; }
    public double BackgroundBlur { get; set; } = 12;
    public bool Use12HourClock { get; set; }
    public bool ShowAmPm { get; set; } = true;
    public double DockZoom { get; set; } = 1.45;
    // Configurações > Geral > Desempenho: tudo muda na hora, sem animação nem transição.
    public bool AnimationsOff { get; set; }

    public string? FontName { get; set; }      // fonte de texto do app; vazio = Inter (padrão)
    public string? CardFontName { get; set; }  // fonte dentro dos cartões; vazio = igual à do app
    public string? DiaryFontName { get; set; } // fonte dentro dos diários; vazio = igual à do app

    // Contorno (borda dos botões "+ Aba"/"+ Cartão", avisos, cartão e foto sob o mouse, perfil na tela de login)
    public bool OutlineEnabled { get; set; } = true;
    public string? OutlineColor { get; set; }  // #RRGGBB; vazio = cores padrão (marrom/pêssego)

    // Som dos relógios da dock (Aparência > Som dos relógios): "chime", "marimba", "harp", "drops", "none" ou
    // "file:<nome>.wav" (importado). Vazio = Sino suave.
    public string? ClockSound { get; set; }

    // Clima (aparece no calendário)
    public bool ShowWeather { get; set; } = true;
    public string? WeatherCity { get; set; }   // o que o usuário digitou; vazio = detectar pelo IP
    public double? WeatherLat { get; set; }
    public double? WeatherLon { get; set; }
    public string? WeatherPlace { get; set; }  // nome do local encontrado, só para mostrar nas configurações

    // Perfil
    public string? UserName { get; set; }
    public string? AvatarPath { get; set; }
    public ImageFrame AvatarFrame { get; set; } = new(); // enquadramento da foto

    // Login das versões sem perfis (0.01). Desde a 0.02 a senha fica na lista de perfis (profiles.json);
    // estes campos só são lidos uma vez, para levar a senha antiga para o primeiro perfil, e depois ficam vazios.
    public bool LoginEnabled { get; set; }
    public string? LoginSalt { get; set; }
    public string? LoginHash { get; set; }
    public string? LoginResetSalt { get; set; }   // senha de reset: usada em "Esqueci a senha"
    public string? LoginResetHash { get; set; }

    // Atalhos de teclado que o usuário mudou: id do atalho → combinação (ex.: "Ctrl+OemPlus").
    // O que não está aqui usa o padrão.
    public Dictionary<string, string> Shortcuts { get; set; } = new();

    // Atalhos desligados pelo usuário (ids). Ex.: "switch-profile" para o Esc não trocar de perfil.
    public List<string> DisabledShortcuts { get; set; } = new();

    /// <summary>Arquivo de onde veio (e para onde volta ao salvar): fica preso ao perfil que o carregou.</summary>
    [JsonIgnore]
    public string? FilePath { get; private set; }

    /// <summary>True se existia um arquivo de configurações mas ele não pôde ser lido (a limpeza de imagens fica desligada).</summary>
    public static bool LoadFailed { get; private set; }

    /// <summary>Carrega as configurações do perfil aberto.</summary>
    public static AppSettings Load()
    {
        LoadFailed = false;

        var settings = LoadFrom(AppPaths.SettingsFile, out var failed);
        LoadFailed = failed;

        settings.BackgroundImagePath = AppPaths.ResolveImage(settings.BackgroundImagePath);
        settings.AvatarPath = AppPaths.ResolveImage(settings.AvatarPath);
        return settings;
    }

    /// <summary>Lê as configurações de um arquivo qualquer (também usado para espiar as de outro perfil na tela de login).</summary>
    public static AppSettings LoadFrom(string file, out bool failed)
    {
        failed = false;

        try
        {
            if (File.Exists(file))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file));
                if (loaded is not null)
                {
                    loaded.BackgroundBlur = Math.Clamp(loaded.BackgroundBlur, 0, 40);
                    loaded.DockZoom = Math.Clamp(loaded.DockZoom, 1.0, 2.0);
                    loaded.Shortcuts ??= new Dictionary<string, string>();
                    loaded.DisabledShortcuts ??= new List<string>();
                    loaded.AvatarFrame = (loaded.AvatarFrame ?? new ImageFrame()).Sanitized();
                    loaded.FilePath = file;
                    return loaded;
                }

                failed = true;
            }
        }
        catch (Exception)
        {
            failed = true;
            // Arquivo corrompido ou sem permissão: volta para os valores padrão.
        }

        return new AppSettings { FilePath = file };
    }

    public void Save()
    {
        try
        {
            var file = FilePath ?? AppPaths.SettingsFile;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception)
        {
            // Salvar é opcional: se falhar, o app continua funcionando.
        }
    }
}
