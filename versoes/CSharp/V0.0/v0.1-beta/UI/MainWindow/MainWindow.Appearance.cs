using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace NanoLeaf;

// Configurações: desempenho (Geral: desligar animações), contorno (cor ou desligado), som dos relógios e fundo da
// tela de login (Aparência). Tudo isso é de cada perfil (os sons importados valem para todos).
public partial class MainWindow
{
    // ---------- Desempenho: desligar todas as animações e transições ----------

    private void InitPerformance()
    {
        AnimationsOffToggle.IsChecked = _settings.AnimationsOff;
        AnimationsOffToggle.IsCheckedChanged += (_, _) =>
        {
            _settings.AnimationsOff = AnimationsOffToggle.IsChecked == true;
            _settings.Save();
            ApplyAnimationMode(_settings.AnimationsOff);
        };
    }

    /// <summary>
    /// Liga/desliga as animações: as do app (Tween termina no próximo quadro, sem zoom das abas) e as pequenas
    /// transições do tema (classe "noanim" na janela, veja App.axaml).
    /// </summary>
    private void ApplyAnimationMode(bool off)
    {
        Tween.Instant = off;

        if (off)
        {
            if (!Classes.Contains("noanim")) Classes.Add("noanim");

            // Abas que estavam com zoom voltam ao tamanho normal na hora.
            _dockTimer.Stop();
            foreach (var scale in _tabScales)
            {
                scale.ScaleX = 1;
                scale.ScaleY = 1;
            }

            foreach (var move in _tabMoves) move.X = 0;
            _tailMove.X = 0;
        }
        else
        {
            Classes.Remove("noanim");
        }
    }

    // ---------- Contorno ----------

    // Cores padrão (as de antes desta opção existir)
    private const string DefaultOutline = "#4A3D31";        // "+ Aba", "+ Cartão", avisos
    private const string DefaultOutlineCard = "#7A6450";    // cartão sob o mouse
    private const string DefaultOutlineAccent = "#E8B993";  // botões e foto sob o mouse, perfil na tela de login

    // Sem contorno, as bordas voltam à cor neutra de sempre (nada muda ao passar o mouse).
    private const string NeutralBorder = "#2A302D";

    private static readonly (string? Color, string Name)[] OutlinePalette =
    {
        (null, "Padrão (marrom)"),
        ("#E8B993", "Pêssego"),
        ("#E8E6E1", "Branco"),
        ("#8A938F", "Cinza"),
        ("#6FCF97", "Verde"),
        ("#5B9BD5", "Azul"),
        ("#A78BFA", "Lilás"),
        ("#F28AB2", "Rosa"),
        ("#E5736B", "Vermelho"),
        ("#E8C766", "Amarelo"),
    };

    private readonly record struct OutlineSet(IBrush Subtle, IBrush Card, IBrush Accent, bool Enabled);

    private bool _outlineBoxBusy;

    /// <summary>As cores do contorno de um perfil (também usadas na tela de login, com as configurações dele).</summary>
    private static OutlineSet OutlineFor(AppSettings? settings)
    {
        if (settings is { OutlineEnabled: false })
        {
            var neutral = Brush.Parse(NeutralBorder);
            return new OutlineSet(Brushes.Transparent, neutral, neutral, false);
        }

        if (settings?.OutlineColor is { } hex && Color.TryParse(hex, out var color))
        {
            // O contorno que fica sempre à mostra usa a cor mais apagada; o de realce, a cor cheia.
            var subtle = new SolidColorBrush(Color.FromArgb(150, color.R, color.G, color.B));
            var full = new SolidColorBrush(color);
            return new OutlineSet(subtle, full, full, true);
        }

        return new OutlineSet(Brush.Parse(DefaultOutline), Brush.Parse(DefaultOutlineCard), Brush.Parse(DefaultOutlineAccent), true);
    }

    private void InitOutline()
    {
        OutlineToggle.IsChecked = _settings.OutlineEnabled;
        OutlineToggle.IsCheckedChanged += (_, _) =>
        {
            _settings.OutlineEnabled = OutlineToggle.IsChecked == true;
            _settings.Save();
            ApplyOutline();
        };

        Ui.OnText(OutlineColorBox, OnOutlineColorTyped);

        ApplyOutline();
    }

    // Troca as cores usadas pelos estilos (App.axaml, via DynamicResource): tudo muda na hora.
    private void ApplyOutline()
    {
        var colors = OutlineFor(_settings);

        if (Application.Current is { } app)
        {
            app.Resources["NanoOutline"] = colors.Subtle;
            app.Resources["NanoOutlineCard"] = colors.Card;
            app.Resources["NanoOutlineAccent"] = colors.Accent;
        }

        OutlineColorSection.IsVisible = _settings.OutlineEnabled;
        OutlinePreview.BorderBrush = colors.Enabled ? colors.Subtle : Brush.Parse(NeutralBorder);
        BuildOutlineSwatches();

        // O campo mostra a cor atual (a não ser que o usuário esteja digitando nele).
        if (!OutlineColorBox.IsFocused)
        {
            _outlineBoxBusy = true;
            OutlineColorBox.Text = _settings.OutlineColor ?? string.Empty;
            _outlineBoxBusy = false;
        }
    }

    private void BuildOutlineSwatches()
    {
        OutlineColors.Children.Clear();

        foreach (var (value, name) in OutlinePalette)
        {
            var chosen = string.Equals(value, _settings.OutlineColor, StringComparison.OrdinalIgnoreCase);
            var fill = value ?? DefaultOutlineCard;

            var swatch = new Border
            {
                Width = 30,
                Height = 30,
                CornerRadius = new CornerRadius(15),
                Margin = new Thickness(0, 0, 8, 8),
                BorderThickness = new Thickness(2),
                BorderBrush = Brush.Parse(chosen ? "#E8E6E1" : "#2A302D"),
                Background = Brush.Parse(fill),
                Cursor = new Cursor(StandardCursorType.Hand),
            };
            ToolTip.SetTip(swatch, value is null ? name : $"{name} ({value})");

            var picked = value;
            swatch.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(swatch).Properties.IsLeftButtonPressed) return;
                e.Handled = true;
                SetOutlineColor(picked);
            };

            OutlineColors.Children.Add(swatch);
        }
    }

    private void SetOutlineColor(string? hex)
    {
        _settings.OutlineColor = hex;
        _settings.Save();

        _outlineBoxBusy = true;
        OutlineColorBox.Text = hex ?? string.Empty;
        _outlineBoxBusy = false;

        ApplyOutline();
    }

    // Cor digitada (#RRGGBB ou RRGGBB). Campo vazio volta para as cores padrão.
    private void OnOutlineColorTyped(string text)
    {
        if (_outlineBoxBusy) return;

        var value = text.Trim();
        if (value.Length == 0)
        {
            if (_settings.OutlineColor is null) return;
            _settings.OutlineColor = null;
            _settings.Save();
            ApplyOutline();
            return;
        }

        if (value.Length == 6 && !value.StartsWith('#')) value = "#" + value;
        if (value.Length != 7 || !Color.TryParse(value, out var color)) return;

        _settings.OutlineColor = Hex(color);
        _settings.Save();
        ApplyOutline();
    }

    // ---------- Fundo da tela de login ----------

    private static readonly (string Key, string Title, string Hint)[] LoginBackgroundChoices =
    {
        (LoginBackgrounds.Card, "Cartão atual", "A imagem do cartão em que você parou, desfocada."),
        (LoginBackgrounds.Cards, "Cartões alternando", "As imagens dos seus cartões, uma por vez, com transição."),
        (LoginBackgrounds.App, "Fundo do app", "O mesmo plano de fundo da tela principal."),
        (LoginBackgrounds.None, "Sem imagem", "Fundo escuro liso."),
    };

    private readonly Dictionary<string, Button> _loginBgTiles = new();

    private void InitLoginBackgroundOption()
    {
        LoginBgOptions.Children.Clear();
        _loginBgTiles.Clear();

        foreach (var (key, title, hint) in LoginBackgroundChoices)
        {
            var tile = MakeTile(title, hint);
            tile.Margin = new Thickness(0, 0, 8, 8); // o UniformGrid não tem espaçamento próprio
            var picked = key;
            tile.Click += (_, _) =>
            {
                if (_profile is not { } profile) return;

                profile.LoginBackground = picked;
                ProfileStore.Save();
                SelectLoginBackgroundTile();
            };

            LoginBgOptions.Children.Add(tile);
            _loginBgTiles[key] = tile;
        }

        SelectLoginBackgroundTile();
    }

    private void SelectLoginBackgroundTile()
    {
        var current = LoginBackgrounds.Normalize(_profile?.LoginBackground);
        foreach (var (key, tile) in _loginBgTiles)
            SetSelected(tile, key == current);
    }

    // ---------- Som dos relógios ----------

    private readonly Dictionary<string, Button> _soundTiles = new();
    private bool _soundPreviewing;  // um som tocando só para ouvir (não é um relógio tocando)

    // Esconde o "Parar" quando o som de prévia acaba.
    private readonly DispatcherTimer _soundPreviewTimer = new();

    private static FilePickerFileType SoundFileType => new("Sons (.wav, .mp3, .ogg)")
    {
        Patterns = ClockSounds.ImportExtensions.Select(e => "*" + e).ToArray(),
    };

    private void InitClockSound()
    {
        ClockSoundImport.Click += async (_, _) => await ImportClockSoundAsync();
        ClockSoundRemove.Click += (_, _) => RemoveClockSound();
        ClockSoundStop.Click += (_, _) => StopSoundPreview();

        _soundPreviewTimer.Tick += (_, _) =>
        {
            _soundPreviewTimer.Stop();
            _soundPreviewing = false;
            ClockSoundStop.IsVisible = false;
        };

        BuildClockSoundOptions();
    }

    private void BuildClockSoundOptions()
    {
        ClockSoundOptions.Children.Clear();
        _soundTiles.Clear();

        foreach (var choice in ClockSounds.Choices())
        {
            var tile = MakeTile(choice.Name, choice.Hint);
            tile.Margin = new Thickness(0, 0, 8, 8); // o UniformGrid não tem espaçamento próprio
            tile.Padding = new Thickness(12, 10);
            tile.VerticalAlignment = VerticalAlignment.Stretch;
            tile.VerticalContentAlignment = VerticalAlignment.Top;
            ToolTip.SetTip(tile, choice.Value == ClockSounds.NoneValue ? "Sem som: só o aviso na tela" : "Clique para escolher e ouvir");

            var picked = choice.Value;
            tile.Click += (_, _) => PickClockSound(picked);

            ClockSoundOptions.Children.Add(tile);
            _soundTiles[choice.Value] = tile;
        }

        SelectClockSoundTile();
    }

    private void SelectClockSoundTile()
    {
        var current = ClockSounds.Normalize(_settings.ClockSound);
        foreach (var (value, tile) in _soundTiles)
            SetSelected(tile, value == current);

        ClockSoundRemove.IsVisible = ClockSounds.IsImported(current);
    }

    private void PickClockSound(string value)
    {
        _settings.ClockSound = value == ClockSounds.DefaultValue ? null : value;
        _settings.Save();
        ClockSoundStatus.IsVisible = false;
        SelectClockSoundTile();
        PreviewClockSound();
    }

    private void PreviewClockSound()
    {
        var file = ClockSounds.FileFor(_settings.ClockSound);
        if (file is null)
        {
            StopSoundPreview();
            return;
        }

        _soundPreviewing = true;
        AlertSound.Play(file);

        ClockSoundStop.IsVisible = true;
        _soundPreviewTimer.Stop();
        _soundPreviewTimer.Interval = TimeSpan.FromSeconds(Math.Max(1, ClockSounds.DurationSeconds(file) + 0.3));
        _soundPreviewTimer.Start();
    }

    // Para só a prévia: um relógio tocando de verdade continua (ele é parado pelo próprio relógio).
    private void StopSoundPreview()
    {
        _soundPreviewTimer.Stop();
        ClockSoundStop.IsVisible = false;

        if (!_soundPreviewing) return;
        _soundPreviewing = false;
        AlertSound.Stop();
    }

    private void SetSoundStatus(string message)
    {
        ClockSoundStatus.Text = message;
        ClockSoundStatus.IsVisible = true;
    }

    // Converte o arquivo escolhido para WAV na pasta de sons do app, escolhe e toca.
    private async Task ImportClockSoundAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Importar som para os relógios",
            AllowMultiple = false,
            FileTypeFilter = new[] { SoundFileType },
        });

        if (files.Count == 0) return;

        var path = files[0].TryGetLocalPath();
        if (path is null)
        {
            SetSoundStatus("Não foi possível abrir esse arquivo.");
            return;
        }

        ClockSoundImport.IsEnabled = false;
        SetSoundStatus("Importando…");
        try
        {
            var (value, problem) = await Task.Run(() => ClockSounds.Import(path));
            if (!SessionLive) return;

            if (value is null)
            {
                SetSoundStatus(problem ?? "Não foi possível importar o som.");
                return;
            }

            _settings.ClockSound = value;
            _settings.Save();
            BuildClockSoundOptions();
            PreviewClockSound();

            var seconds = ClockSounds.DurationSeconds(ClockSounds.FileFor(value));
            var note = seconds >= ClockSounds.MaxSeconds - 0.5 ? $" Só os primeiros {ClockSounds.MaxSeconds} segundos são usados." : string.Empty;
            SetSoundStatus($"“{ClockSounds.NameFor(value)}” importado e escolhido.{note}");
        }
        finally
        {
            ClockSoundImport.IsEnabled = true;
        }
    }

    private void RemoveClockSound()
    {
        var current = ClockSounds.Normalize(_settings.ClockSound);
        if (!ClockSounds.IsImported(current)) return;

        var name = ClockSounds.NameFor(current);

        // Se ele estiver tocando (prévia ou relógio), para antes: no Windows o arquivo fica preso enquanto toca.
        _soundPreviewing = true;
        StopSoundPreview();

        if (!ClockSounds.Remove(current))
        {
            SetSoundStatus("Não foi possível remover esse som agora. Tente de novo em instantes.");
            return;
        }

        _settings.ClockSound = null;
        _settings.Save();
        BuildClockSoundOptions();
        SetSoundStatus($"“{name}” foi removido do app (o arquivo original não foi apagado). Voltou para o Sino suave.");
    }
}
