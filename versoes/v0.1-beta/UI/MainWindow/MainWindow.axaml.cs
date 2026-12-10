using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ShapePath = Avalonia.Controls.Shapes.Path;

namespace NanoLeaf;

public partial class MainWindow : Window
{
    // ---------- Tipos de cartão: nomes e descrições ----------
    // (o enum CardType e as classes CardInfo/TabInfo ficam em Models.cs)

    private static string TypeName(CardType type) => type switch
    {
        CardType.Tasks => "Tarefas",
        CardType.Notes => "Anotação",
        CardType.Mixed => "Misto",
        _ => type.ToString(),
    };

    // Descrição curta (cabe no quadradinho do painel de novo cartão).
    private static string TypeHint(CardType type) => type switch
    {
        CardType.Tasks => "Lista e calendário",
        CardType.Notes => "Texto livre",
        CardType.Mixed => "Blocos com “/”",
        _ => string.Empty,
    };

    // Palavras extras para a lupa do painel (ex.: "tabela" encontra o Misto, que tem tabelas).
    private static string TypeKeywords(CardType type) => type switch
    {
        CardType.Tasks => "tarefas checkbox calendário lembretes lista",
        CardType.Notes => "anotação nota texto escrever",
        CardType.Mixed => "misto texto tarefas calendário tabela planilha blocos notion",
        _ => string.Empty,
    };

    private sealed record NewItem(string Name, CardType Type);

    private sealed record SettingsSection(string Title, string Body);

    private const string GeneralTitle = "Geral";
    private const string AppearanceTitle = "Aparência";
    private const string ShortcutsTitle = "Atalhos";
    private const string DataTitle = "Dados";

    private static readonly SettingsSection[] SettingsSections =
    {
        new(GeneralTitle, string.Empty),
        new(AppearanceTitle, string.Empty),
        new(ShortcutsTitle, string.Empty),
        new(DataTitle, string.Empty),
        new("Sobre", "Nano Leaf · versão 0.1 (Beta) (C#).\nOrganizador pessoal para Windows, Linux, macOS, Android (em breve), iPhone (em breve)."),
    };

    private static readonly CultureInfo Pt = new("pt-BR");

    // Cores usadas em sequência nos cartões novos (quando não há imagem).
    private static readonly (string From, string To)[] Palette =
    {
        ("#0B3D2E", "#10261F"),
        ("#1E2A4A", "#0F1424"),
        ("#4A2A1E", "#241410"),
        ("#3A3A1A", "#1C1C0E"),
        ("#3A1E4A", "#1A0F24"),
        ("#1E4A4A", "#0F2424"),
    };

    // ---------- Estado ----------

    private AppSettings _settings = new(); // as do perfil que entrou (carregadas em StartSession)

    private readonly List<TabInfo> _tabs = new();
    private TabInfo _homeTab = null!;
    private int _tabIndex;

    // Altura da faixa de título em que o app se estende (0 quando a barra é a do sistema).
    private double _titleBarHeight = 36;

    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _cleanupTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private bool _picking;
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _reminderTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly DispatcherTimer _weatherTimer = new() { Interval = TimeSpan.FromMinutes(15) };

    // Salvamento automático: só grava quando o conteúdo mudou desde a última vez.
    private string _lastSaved = string.Empty;

    // Lembretes já avisados nesta execução (calendário + dia + texto), para não repetir o aviso.
    private readonly HashSet<(CalendarData Calendar, DateOnly Day, string Text)> _announced = new();

    // Zoom da barra de abas (estilo dock do macOS). O tamanho máximo vem das configurações.
    private const double DockRadius = 110; // distância (px) até o efeito sumir
    private const double DockEasing = 0.35; // 0..1: quanto maior, mais rápida a animação

    private readonly List<Button> _tabButtons = new();
    private readonly List<ScaleTransform> _tabScales = new();
    private readonly List<TranslateTransform> _tabMoves = new();
    private readonly TranslateTransform _tailMove = new();
    private readonly DispatcherTimer _dockTimer = new(DispatcherPriority.Render)
    {
        Interval = TimeSpan.FromMilliseconds(16),
    };
    private bool _dockInside;
    private double _dockPointerX;

    // Plano de fundo (duas camadas para a transição)
    private Image _bgFront = null!;
    private Image _bgBack = null!;
    private Bitmap? _bgCurrent;
    private TweenHandle? _bgTween;
    private string? _bgPath;                 // arquivo do fundo mostrado (ou a caminho)
    private int _bgWidth;                    // largura com que foi carregado (menor = mais desfocado)
    private int _bgRequest;                  // número do último pedido: respostas atrasadas são ignoradas
    private DispatcherTimer? _bgDebounce;    // espera o controle de desfoque parar de mexer antes de recarregar
    private bool _saving;                    // há um salvamento em andamento em segundo plano
    private int _weatherFailures;            // falhas seguidas do clima (aumenta o intervalo entre tentativas)

    // Edição de cartão (cor e enquadramento da imagem) e do perfil (enquadramento da foto)
    private ImageFrame _editFrame = new();
    private string _editFrom = "#0B3D2E";
    private string _editTo = "#10261F";
    private bool _colorBoxBusy;              // true enquanto o programa (e não o usuário) preenche o campo de cor
    private FrameEditor _editFrameEditor = null!;
    private FrameEditor _profileFrameEditor = null!;
    private ImageFrame _pendingFrame = new();

    // Animações
    private TweenHandle? _cardTween;
    private TweenHandle? _interiorTween;
    private readonly TranslateTransform _cardMove = new();
    private readonly TranslateTransform _bannerMove = new();
    private readonly TranslateTransform _bodyMove = new();
    private bool _interiorOpen;

    // Painéis sobre a janela
    private Action? _overlayCancel;
    private TaskCompletionSource<NewItem?>? _promptTcs;
    private TaskCompletionSource<bool>? _confirmTcs;

    private readonly Dictionary<CardType, Button> _typeTiles = new();
    private CardType _pickedType = CardType.Tasks;
    private readonly List<Button> _settingsTiles = new();

    // Edição de cartão
    private CardInfo? _editCard;
    private Bitmap? _editImage;
    private string? _editImagePath;
    private int _editPos;

    // Perfil
    private Bitmap? _avatar;
    private Bitmap? _pendingAvatar;
    private string? _pendingAvatarPath;

    private ContextMenu _cardMenu = null!;

    private TabInfo Current => _tabs[_tabIndex];

    private CardInfo? CurrentCard =>
        Current.Cards.Count > 0 ? Current.Cards[Math.Clamp(Current.CardIndex, 0, Current.Cards.Count - 1)] : null;

    public MainWindow()
    {
        InitializeComponent();

        // Windows e macOS: o app se estende sobre a barra de título (só ficam o ícone, o nome e os
        // botões do sistema). No Linux o suporte varia entre gerenciadores de janela, então fica a barra normal.
        if (OperatingSystem.IsLinux())
        {
            ExtendClientAreaToDecorationsHint = false;
            TitleStrip.IsVisible = false;
            _titleBarHeight = 0;
            MainView.Margin = new Thickness(40, 24, 40, 20);
        }
        else if (OperatingSystem.IsMacOS())
        {
            TitleBrand.Margin = new Thickness(80, 0, 0, 0); // espaço para os botões do sistema, que ficam à esquerda
        }

        InteriorBack.Margin = new Thickness(28, _titleBarHeight + 14, 0, 0);
        InteriorChip.Margin = new Thickness(0, _titleBarHeight + 14, 28, 0);

        // Arrastar a janela pela faixa do topo e duplo clique para maximizar/restaurar, como numa barra de título normal.
        // (Em alguns sistemas o próprio sistema já trata isso; nesse caso este código simplesmente não é chamado.)
        TitleStrip.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;

            if (e.ClickCount == 2)
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            else
                BeginMoveDrag(e);
        };

        _bgFront = BgImageA;
        _bgBack = BgImageB;

        // Outra cópia do app foi aberta: esta janela vem para a frente em vez de abrir uma segunda.
        SingleInstance.ShowRequested += OnShowRequested;

        // Atalhos de teclado (fase "tunnel": funcionam mesmo com um campo de texto em foco)
        AddHandler(KeyDownEvent, (object? _, KeyEventArgs e) => OnShortcutKey(e), RoutingStrategies.Tunnel);

        // Botões extras do mouse (voltar / avançar uma etapa) e modo de repouso
        AddHandler(PointerPressedEvent, (object? _, PointerPressedEventArgs e) => OnWindowPointerPressed(e), RoutingStrategies.Tunnel);

        // Painéis: Esc ou clique fora cancela; cada painel tem seus botões.
        Scrim.PointerPressed += (_, _) => _overlayCancel?.Invoke();
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;

            if (Overlay.IsVisible)
            {
                _overlayCancel?.Invoke();
                e.Handled = true;
            }
            else if (_loginActive)
            {
                e.Handled = true; // na tela de login o Esc não faz nada
            }
            else if (_diaryActive)
            {
                DiaryEscape();
                e.Handled = true;
            }
            else if (_interiorOpen)
            {
                LeaveInterior(); // se o cartão veio da busca rápida, volta para onde você estava
                e.Handled = true;
            }
        };


        ConfirmOk.Click += (_, _) => CloseConfirm(true);
        ConfirmCancel.Click += (_, _) => CloseConfirm(false);

        // Painel de senha (diários e login) e tela de login com os perfis. Nada de dados é lido antes de alguém entrar.
        InitPasswordPrompt();
        InitAccount();

        Closing += (_, _) => SaveSessionOnClose();
        Closed += (_, _) =>
        {
            SingleInstance.ShowRequested -= OnShowRequested;
            EndSession();
        };

        Opened += (_, _) => ShowLogin();
    }

    // ---------- Sessão: o perfil que entrou ----------

    /// <summary>
    /// Carrega os dados do perfil e monta o app. Chamado uma única vez por janela, quando alguém entra
    /// (trocar de perfil abre uma janela nova, veja SwitchProfile).
    /// </summary>
    private void StartSession(ProfileInfo profile)
    {
        if (_sessionStarted) return;

        _profile = profile;
        AppPaths.UseProfile(profile);
        _dataDir = profile.FullDir;
        Directory.CreateDirectory(_dataDir);

        // Um backup importado para este perfil (preparado antes) entra agora, antes de qualquer dado ser lido.
        BackupService.ApplyPendingImport();

        _settings = AppSettings.Load();
        ApplyAnimationMode(_settings.AnimationsOff); // "Desligar todas as animações" deste perfil

        // Nome e foto vêm da lista de perfis (é o que a tela de login mostra); a senha de login da 0.01 já foi levada para lá.
        _settings.UserName = profile.Name;
        _settings.AvatarPath = AppPaths.ResolveImage(profile.AvatarPath);
        _settings.AvatarFrame = profile.AvatarFrame;
        _settings.LoginEnabled = false;
        _settings.LoginSalt = _settings.LoginHash = _settings.LoginResetSalt = _settings.LoginResetHash = null;

        _sessionStarted = true;

        _avatar = ImageCache.Get(_settings.AvatarPath, ImageCache.AvatarWidth);

        LoadTabs();
        BuildTypePicker();
        InitTypeSearch();
        BuildSettingsNav();
        BuildShortcuts();
        BuildShortcutsPage();
        InitSearch();
        BuildCardMenu();
        InitAppearance();
        InitPerformance();
        InitFont();
        InitOutline();
        InitClockSound();
        InitLoginBackgroundOption();
        InitData();
        InitProfile();
        InitRest();
        InitDiary();
        UpdateAvatar();

        // Transformações usadas pelas animações
        CardBorder.RenderTransform = _cardMove;
        InteriorBannerLayer.RenderTransform = _bannerMove;
        InteriorBody.RenderTransform = _bodyMove;

        PrevButton.Click += (_, _) => MoveCard(-1);
        NextButton.Click += (_, _) => MoveCard(+1);
        CardBorder.Tapped += (_, _) => OpenInterior();
        NewTabButton.Click += async (_, _) => await CreateTabAsync();
        NewCardButton.Click += async (_, _) => await CreateCardAsync();
        SettingsButton.Click += (_, _) => OpenSettings();
        ProfileButton.Click += (_, _) => OpenProfile();

        // Interior do cartão
        InteriorBack.Click += (_, _) => LeaveInterior();
        InteriorPrev.Click += (_, _) => NavigateInterior(-1);
        InteriorNext.Click += (_, _) => NavigateInterior(+1);

        _cleanupTimer.Tick += (_, _) => CleanUnusedImages();

        // Imagens antigas (de antes da compressão) são otimizadas uma única vez, em segundo plano,
        // alguns segundos depois de entrar para não competir com o carregamento inicial.
        RequestImageCleanup();
        _ = Task.Run(async () =>
        {
            await Task.Delay(8000);
            if (SessionLive) ImageOptimizer.OptimizeLibrary();
        });

        PromptOk.Click += (_, _) => ConfirmPrompt();
        PromptCancel.Click += (_, _) => ClosePrompt(null);
        PromptBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) ConfirmPrompt();
        };

        EditSave.Click += (_, _) => SaveEdit();
        EditCancel.Click += (_, _) => CloseEdit();
        EditTitleBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) SaveEdit();
        };
        EditPickImage.Click += async (_, _) => await PickEditImageAsync();
        EditRemoveImage.Click += (_, _) =>
        {
            _editImage = null;
            _editImagePath = null;
            _editFrame = new ImageFrame();
            UpdateEditView();
        };

        // Ajuste de posição/zoom da imagem do cartão e da foto do perfil, e cor do cartão
        _editFrameEditor = new FrameEditor(280, 108, circle: false);
        _editFrameEditor.Changed += UpdateEditPreview;
        EditFrameHost.Child = _editFrameEditor;

        _profileFrameEditor = new FrameEditor(160, 160, circle: true);
        _profileFrameEditor.Changed += UpdateProfilePreview;
        ProfileFrameHost.Child = _profileFrameEditor;

        Ui.OnText(EditColorBox, OnEditColorTyped);
        EditMoveLeft.Click += (_, _) =>
        {
            _editPos--;
            UpdateEditView();
        };
        EditMoveRight.Click += (_, _) =>
        {
            _editPos++;
            UpdateEditView();
        };

        SettingsClose.Click += (_, _) => HideOverlay();

        // Zoom da barra de abas
        TailPanel.RenderTransform = _tailMove;
        _dockTimer.Tick += (_, _) => StepDock();
        TabBar.PointerMoved += (_, e) =>
        {
            _dockPointerX = e.GetPosition(TabsPanel).X;
            _dockInside = true;
            if (!_settings.AnimationsOff) _dockTimer.Start(); // animações desligadas: sem zoom
        };
        TabBar.PointerExited += (_, _) =>
        {
            _dockInside = false;
            if (!_settings.AnimationsOff) _dockTimer.Start();
        };

        UpdateClock();
        _clockTimer.Tick += (_, _) =>
        {
            UpdateClock();
            if (_restActive) ScheduleRestClock();
        };
        _clockTimer.Start();

        _saveTimer.Tick += (_, _) => _ = SaveStateAsync();
        _saveTimer.Start();

        _reminderTimer.Tick += (_, _) => CheckReminders();
        _reminderTimer.Start();

        _weatherTimer.Tick += (_, _) => _ = RefreshWeatherAsync(false);
        _weatherTimer.Start();
        WeatherService.Changed += UpdateClock; // o clima aparece ao lado da data
        _sessionCleanup.Add(() => WeatherService.Changed -= UpdateClock);

        BuildTabs();
        InitClocks();
        Refresh();
        RecordNav(); // primeira etapa do histórico

        // Avisos de hoje e clima.
        Dispatcher.UIThread.Post(CheckReminders);
        _ = RefreshWeatherAsync(false);
    }

    // Outra cópia do app tentou abrir (chega fora da thread da interface).
    private void OnShowRequested() => Dispatcher.UIThread.Post(() =>
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;

        Show();
        Activate();

        // Alguns sistemas só trazem a janela para a frente se ela ficar "no topo" por um instante.
        Topmost = true;
        Topmost = false;
    });

    // Carrega em segundo plano a imagem dos cartões vizinhos, para a troca não travar.
    private void PrefetchNeighbors()
    {
        var cards = Current.Cards;
        if (cards.Count < 2) return;

        var index = Current.CardIndex;
        var next = cards[(index + 1) % cards.Count].ImagePath;
        var previous = cards[(index - 1 + cards.Count) % cards.Count].ImagePath;
        ImageCache.Prefetch(new[] { next, previous }, ImageCache.CardWidth);
    }

    // ---------- Salvamento do estado (abas e cartões) ----------

    private void LoadTabs()
    {
        var saved = StateStore.Load();
        if (saved is { } state)
        {
            _tabs.AddRange(state.Tabs);
            _tabIndex = Math.Clamp(state.Selected, 0, _tabs.Count - 1);
            _homeTab = _tabs[0];
            _clocks.AddRange(state.Clocks);
            _lastSaved = StateStore.Capture(_tabs, _tabIndex, _clocks);
        }
        else
        {
            SeedTabs();
        }
    }

    private void SeedTabs()
    {
        // Só existe a aba Início (fixa). As outras são criadas pelo usuário com "+ Aba".
        _homeTab = new TabInfo("Início");

        // Um cartão de exemplo de cada tipo.
        var seeds = new[]
        {
            ("Criação de conteúdo", CardType.Mixed),
            ("Estudos", CardType.Notes),
            ("Projetos", CardType.Tasks),
        };

        for (var i = 0; i < seeds.Length; i++)
        {
            var (from, to) = Palette[i % Palette.Length];
            _homeTab.Cards.Add(new CardInfo(seeds[i].Item1, seeds[i].Item2, from, to));
        }

        _tabs.Add(_homeTab);
    }

    // A cada 2 segundos: só grava se algo mudou (comparando o JSON), e a gravação no disco roda em segundo
    // plano para a interface não engasgar.
    private async Task SaveStateAsync()
    {
        if (_saving || !SessionLive) return;

        var json = StateStore.Capture(_tabs, _tabIndex, _clocks);
        if (json == _lastSaved) return;

        _saving = true;
        try
        {
            var file = DataFile("state.json"); // preso ao perfil desta sessão
            if (await Task.Run(() => StateStore.Write(json, file)))
            {
                _lastSaved = json;
                RequestImageCleanup(); // cartão ou aba removido? as imagens que sobraram saem da pasta
            }
        }
        finally
        {
            _saving = false;
        }
    }

    // ---------- Limpeza das imagens que não são mais usadas ----------

    // Pede uma limpeza (agrupa vários pedidos seguidos numa só, alguns segundos depois).
    private void RequestImageCleanup()
    {
        // Sem sessão (tela de login, janela fechando) não há como saber o que está em uso: nunca limpa.
        if (!SessionLive) return;
        if (StateStore.LoadFailed || AppSettings.LoadFailed) return; // sem saber o que está em uso, não apaga nada

        _cleanupTimer.Stop();
        _cleanupTimer.Start();
    }

    private void CleanUnusedImages()
    {
        _cleanupTimer.Stop();
        if (!SessionLive) return;

        // Só limpa com tudo salvo em disco (assim um travamento nunca deixa o arquivo de estado apontando para uma
        // imagem que já foi apagada) e sem uma imagem sendo escolhida agora.
        if (_picking || StateStore.Capture(_tabs, _tabIndex, _clocks) != _lastSaved)
        {
            RequestImageCleanup();
            return;
        }

        var used = new List<string?>();
        foreach (var tab in _tabs)
            used.AddRange(tab.Cards.Select(c => c.ImagePath));

        used.Add(_settings.BackgroundImagePath);
        used.Add(_settings.AvatarPath);

        // Imagens dos diários (inclusive dos ocultos). Se o arquivo de diários não puder ser lido, não apaga nada.
        _diaries ??= DiaryStore.Load();
        if (DiaryStore.LoadFailed) return;
        used.AddRange(_diaries.Select(d => d.ImagePath));

        if (Overlay.IsVisible) // painel aberto: a imagem que está sendo editada ainda não foi salva
        {
            used.Add(_editImagePath);
            used.Add(_pendingAvatarPath);
            used.Add(_diaryFormImagePath);
        }

        var imagesDir = DataFile("images"); // só a pasta de imagens do perfil desta sessão
        _ = Task.Run(() => ImageStore.DeleteUnused(used, imagesDir));
    }

    // Ao fechar: grava na hora (e espera uma gravação em andamento terminar, pois o arquivo tem trava).
    private void SaveStateNow()
    {
        if (!_sessionStarted) return;

        var json = StateStore.Capture(_tabs, _tabIndex, _clocks);
        if (json == _lastSaved) return;

        if (StateStore.Write(json, DataFile("state.json")))
            _lastSaved = json;
    }

    // ---------- Imagens e plano de fundo ----------

    /// <summary>Abre o seletor, copia a imagem para a pasta do app e devolve o novo caminho e a imagem carregada.</summary>
    private async Task<(string Path, Bitmap Bitmap)?> PickImageAsync(string title, int width, int maxSide = ImageOptimizer.PhotoSide)
    {
        _picking = true; // enquanto escolhe/importa, a limpeza de imagens espera
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                FileTypeFilter = new[] { FilePickerFileTypes.ImageAll },
            });

            if (files.Count == 0) return null;

            var original = files[0].TryGetLocalPath();
            if (original is null) return null;

            // Copiar e decodificar uma foto grande leva um instante: faz fora da thread da interface.
            var (stored, bitmap) = await Task.Run(() =>
            {
                var copy = ImageStore.Import(original, maxSide, DataFile("images"));
                return (copy, ImageCache.Get(copy, width));
            });

            if (bitmap is null) return null;

            return (stored, bitmap);
        }
        finally
        {
            _picking = false;
        }
    }

    // Proporção do cartão no carrossel agora (a imagem é enquadrada para essa proporção).
    private double CardAspectNow() =>
        CardBorder.Bounds.Width > 50 && CardBorder.Bounds.Height > 50
            ? CardBorder.Bounds.Width / CardBorder.Bounds.Height
            : ImageFraming.CardAspect;

    private IBrush CardBackground(CardInfo card, Bitmap? image) =>
        CardBackground(card.From, card.To, image, card.Frame, CardAspectNow());

    private static IBrush CardBackground(string from, string to, Bitmap? image, ImageFrame? frame, double aspect)
    {
        if (image is not null)
            return ImageFraming.Brush(image, frame, aspect);

        return new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(SafeColor(from, "#0B3D2E"), 0),
                new GradientStop(SafeColor(to, "#10261F"), 1),
            },
        };
    }

    private static Color SafeColor(string text, string fallback) =>
        Color.TryParse(text, out var color) ? color : Color.Parse(fallback);

    /// <summary>
    /// Escolhe a imagem de fundo: a do cartão atual (se a opção estiver ligada e ele tiver imagem)
    /// ou a imagem escolhida nas configurações.
    /// </summary>
    private void UpdateBackground()
    {
        var path = _settings.BackgroundImagePath;
        if (_settings.UseCardImageAsBackground && CurrentCard is { Image: not null } card)
            path = card.ImagePath;

        _ = SetBackgroundAsync(path);
    }

    // O desfoque vem da redução: quanto mais desfoque, menor a largura com que a imagem é carregada
    // (e a ampliação suave a deixa borrada). Sem desfoque, usa a mesma imagem que o cartão já tem em cache.
    private int BackgroundWidth()
    {
        var radius = _settings.BackgroundBlur;
        if (radius < 0.5) return ImageCache.CardWidth;

        return (int)Math.Clamp(1600 / (1 + radius * 0.5), 48, 1600);
    }

    private async Task SetBackgroundAsync(string? path)
    {
        var width = BackgroundWidth();
        if (path == _bgPath && width == _bgWidth) return;

        _bgPath = path;
        _bgWidth = width;
        var request = ++_bgRequest;

        if (string.IsNullOrEmpty(path))
        {
            ShowBackground(null);
            return;
        }

        if (ImageCache.TryGet(path, width, out var cached))
        {
            ShowBackground(cached);
            return;
        }

        // Não está no cache: carrega fora da thread da interface e mostra quando chegar.
        var keepSmall = _settings.BackgroundBlur < 0.5;
        var loaded = await Task.Run(() => ImageCache.Get(path, width, keepSmall));

        if (request == _bgRequest) // se já pediram outra imagem nesse meio-tempo, esta é ignorada
            ShowBackground(loaded);
    }

    // Transição suave (fade cruzado) entre a imagem de fundo atual e a nova.
    private void ShowBackground(Bitmap? bitmap)
    {
        if (ReferenceEquals(bitmap, _bgCurrent)) return;
        _bgCurrent = bitmap;

        _bgTween?.Complete();

        var incoming = _bgBack;
        var outgoing = _bgFront;
        incoming.Source = bitmap;

        _bgTween = Tween.Run(550, t =>
        {
            var e = Tween.InOut(t);
            incoming.Opacity = bitmap is null ? 0 : e;
            outgoing.Opacity = 1 - e;
        }, () =>
        {
            outgoing.Source = null;
            outgoing.Opacity = 0;
            _bgFront = incoming;
            _bgBack = outgoing;
        });
    }

    // Chamado a cada mexida no controle de desfoque: espera ele parar (0,2 s) antes de recarregar a imagem.
    private void ScheduleBackgroundRefresh()
    {
        if (_bgDebounce is null)
        {
            _bgDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            _bgDebounce.Tick += (_, _) =>
            {
                _bgDebounce.Stop();
                _settings.Save();
                UpdateBackground();
            };
        }

        _bgDebounce.Stop();
        _bgDebounce.Start();
    }

    // ---------- Painéis sobre a janela ----------

    private void ShowPanel(Control panel, Action cancel)
    {
        HidePasswords();
        PromptPanel.IsVisible = false;
        SearchPanel.IsVisible = false;
        Scrim.Opacity = 1; // a busca rápida escurece menos; os outros painéis voltam ao normal
        EditPanel.IsVisible = false;
        ConfirmPanel.IsVisible = false;
        ProfilePanel.IsVisible = false;
        SettingsPanel.IsVisible = false;
        DiaryPanel.IsVisible = false;
        DiaryUnlockPanel.IsVisible = false;
        LoginPanel.IsVisible = false;
        NewProfilePanel.IsVisible = false;
        ClockPanel.IsVisible = false;

        panel.IsVisible = true;
        _overlayCancel = cancel;
        Overlay.IsVisible = true;
    }

    private void HideOverlay()
    {
        HidePasswords();
        StopSoundPreview(); // a prévia do som (Aparência) não continua depois de fechar as configurações

        // O foco do teclado não pode ficar num campo do painel que vai sumir: um campo escondido continuaria
        // recebendo as teclas (era o que travava o Esc depois da busca rápida).
        if (FocusIsInside(Overlay)) FocusManager?.ClearFocus();

        Overlay.IsVisible = false;
        RequestImageCleanup(); // edição cancelada: a imagem escolhida e não usada pode ir embora
        _overlayCancel = null;
    }

    // O elemento com o foco do teclado está dentro deste controle?
    private bool FocusIsInside(Control container)
    {
        for (var node = FocusManager?.GetFocusedElement() as StyledElement; node is not null; node = node.Parent)
        {
            if (ReferenceEquals(node, container)) return true;
        }

        return false;
    }

    // --- Nova aba / novo cartão ---

    private Task<NewItem?> AskAsync(string title, string watermark, bool pickType)
    {
        PromptTitle.Text = title;
        PromptBox.Watermark = watermark;
        PromptBox.Text = string.Empty;
        TypeSection.IsVisible = pickType;
        ResetTypeSearch();
        if (pickType) SelectType(CardType.Tasks);

        ShowPanel(PromptPanel, () => ClosePrompt(null));

        var tcs = new TaskCompletionSource<NewItem?>();
        _promptTcs = tcs;

        // O foco só funciona depois que o painel aparece no layout.
        Dispatcher.UIThread.Post(() => PromptBox.Focus());
        return tcs.Task;
    }

    private void ConfirmPrompt()
    {
        var text = PromptBox.Text?.Trim();
        if (string.IsNullOrEmpty(text)) return;

        ClosePrompt(new NewItem(text, _pickedType));
    }

    private void ClosePrompt(NewItem? result)
    {
        HideOverlay();

        var tcs = _promptTcs;
        _promptTcs = null;
        tcs?.TrySetResult(result);
    }

    private void BuildTypePicker()
    {
        foreach (var type in Enum.GetValues<CardType>())
        {
            var tile = MakeTile(TypeName(type), TypeHint(type));
            tile.Margin = new Thickness(0, 0, 8, 8); // o UniformGrid não tem espaçamento próprio
            tile.Padding = new Thickness(12, 10);
            tile.VerticalAlignment = VerticalAlignment.Stretch;           // todos da mesma altura, alinhados
            tile.VerticalContentAlignment = VerticalAlignment.Top;
            var picked = type;
            tile.Click += (_, _) => SelectType(picked);

            TypePicker.Children.Add(tile);
            _typeTiles[type] = tile;
        }

        SelectType(_pickedType);
    }

    private void SelectType(CardType type)
    {
        _pickedType = type;
        foreach (var (key, tile) in _typeTiles)
            SetSelected(tile, key == type);
    }

    // --- Confirmação ---

    private Task<bool> ConfirmAsync(string title, string message, string okText = "Excluir")
    {
        ConfirmTitle.Text = title;
        ConfirmMessage.Text = message;
        ConfirmOk.Content = okText;

        ShowPanel(ConfirmPanel, () => CloseConfirm(false));

        var tcs = new TaskCompletionSource<bool>();
        _confirmTcs = tcs;
        return tcs.Task;
    }

    private void CloseConfirm(bool result)
    {
        HideOverlay();

        var tcs = _confirmTcs;
        _confirmTcs = null;
        tcs?.TrySetResult(result);
    }

    // --- Editar cartão ---

    private void OpenEdit(CardInfo card)
    {
        _editCard = card;
        _editImage = card.Image;
        _editImagePath = card.ImagePath;
        _editFrame = card.Frame.Clone();
        _editFrom = card.From;
        _editTo = card.To;
        _editPos = Current.Cards.IndexOf(card);
        EditTitleBox.Text = card.Title;
        EditScroll.MaxHeight = Math.Max(320, Root.Bounds.Height - 90); // o painel rola se a janela for baixa
        UpdateEditView();

        ShowPanel(EditPanel, CloseEdit);

        Dispatcher.UIThread.Post(() =>
        {
            EditTitleBox.Focus();
            EditTitleBox.SelectAll();
        });
    }

    private void UpdateEditView()
    {
        if (_editCard is null) return;

        var count = Current.Cards.Count;
        UpdateEditPreview();
        _editFrameEditor.Show(_editImage, _editFrame);
        BuildEditColors();
        EditColorNote.Text = _editImage is null
            ? "A cor aparece no cartão e no topo dele quando está aberto."
            : "Com imagem, a cor fica escondida; ela volta se você remover a imagem.";
        EditRemoveImage.IsEnabled = _editImage is not null;
        EditPositionText.Text = $"Posição {_editPos + 1} de {count}";
        EditMoveLeft.IsEnabled = _editPos > 0;
        EditMoveRight.IsEnabled = _editPos < count - 1;
    }

    private void UpdateEditPreview()
    {
        if (_editCard is null) return;

        EditPreview.Background = CardBackground(_editFrom, _editTo, _editImage, _editFrame, 112.0 / 64.0);
    }

    private async Task PickEditImageAsync()
    {
        var picked = await PickImageAsync("Escolher imagem do cartão", ImageCache.CardWidth);
        if (picked is not { } p) return;

        _editImage = p.Bitmap;
        _editImagePath = p.Path;
        _editFrame = new ImageFrame(); // imagem nova: começa centralizada, sem zoom
        UpdateEditView();
    }

    private void SaveEdit()
    {
        if (_editCard is null) return;

        var title = EditTitleBox.Text?.Trim();
        if (string.IsNullOrEmpty(title)) return;

        var card = _editCard;
        card.Title = title;
        card.ImagePath = _editImagePath;
        card.Frame = _editFrame;
        card.From = _editFrom;
        card.To = _editTo;

        var cards = Current.Cards;
        cards.Remove(card);
        cards.Insert(Math.Clamp(_editPos, 0, cards.Count), card);
        Current.CardIndex = cards.IndexOf(card);

        CloseEdit();

        ResetCardVisual();
        Refresh();
    }

    private void CloseEdit()
    {
        _editCard = null;
        HideOverlay();
    }

    // --- Perfil ---

    private void InitProfile()
    {
        ProfilePickPhoto.Click += async (_, _) =>
        {
            var picked = await PickImageAsync("Escolher foto do perfil", ImageCache.AvatarWidth, ImageOptimizer.AvatarSide);
            if (picked is not { } p) return;

            _pendingAvatarPath = p.Path;
            _pendingAvatar = p.Bitmap;
            _pendingFrame = new ImageFrame();
            UpdateProfilePreview();
            _profileFrameEditor.Show(_pendingAvatar, _pendingFrame);
            ShowProfileAdjust(true); // foto nova: já abre o ajuste
        };

        // O ajuste da foto (mover e zoom) fica escondido até ser pedido, para o menu ficar compacto.
        ProfileAdjustPhoto.Click += (_, _) => ShowProfileAdjust(!ProfileFrameHost.IsVisible);

        ProfileRemovePhoto.Click += (_, _) =>
        {
            _pendingAvatarPath = null;
            _pendingAvatar = null;
            _pendingFrame = new ImageFrame();
            UpdateProfilePreview();
            _profileFrameEditor.Show(null, _pendingFrame);
            ShowProfileAdjust(false);
        };

        ProfileSave.Click += (_, _) => SaveProfile();
        ProfileCancel.Click += (_, _) => HideOverlay();
        ProfileNameBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) SaveProfile();
        };

        // A inicial no círculo acompanha o que é digitado.
        ProfileNameBox.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBox.TextProperty) return;
            UpdateProfilePreview();
            ProfileError.IsVisible = false;
        };

        // Conta: senha, trocar de perfil e excluir
        ProfileSetPassword.Click += async (_, _) => await SetProfilePasswordAsync();
        ProfileSwitch.Click += (_, _) => SwitchProfile();
        ProfileDelete.Click += async (_, _) => await DeleteProfileAsync();
    }

    private void OpenProfile()
    {
        ProfileError.IsVisible = false;
        RefreshProfileAccount();
        _pendingAvatar = _avatar;
        _pendingAvatarPath = _settings.AvatarPath;
        _pendingFrame = _settings.AvatarFrame.Clone();
        ProfileNameBox.Text = _settings.UserName ?? string.Empty;
        UpdateProfilePreview();
        _profileFrameEditor.Show(_pendingAvatar, _pendingFrame);
        ShowProfileAdjust(false);

        ShowPanel(ProfilePanel, HideOverlay);

        Dispatcher.UIThread.Post(() =>
        {
            ProfileNameBox.Focus();
            ProfileNameBox.SelectAll();
        });
    }

    private void UpdateProfilePreview()
    {
        ProfilePreview.Child = MakeAvatar(76, ProfileNameBox.Text, _pendingAvatar, _pendingFrame);
        ProfileRemovePhoto.IsEnabled = _pendingAvatar is not null;
        ProfileAdjustPhoto.IsEnabled = _pendingAvatar is not null;
    }

    private void ShowProfileAdjust(bool show)
    {
        show &= _pendingAvatar is not null;
        ProfileFrameHost.IsVisible = show;
        ProfileAdjustPhoto.Content = show ? "Ocultar ajuste" : "Ajustar foto";
    }

    private void SaveProfile()
    {
        var name = ProfileNameBox.Text?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            ProfileError.Text = "Digite um nome: ele aparece na tela de login.";
            ProfileError.IsVisible = true;
            ProfileNameBox.Focus();
            return;
        }

        _settings.UserName = name;
        _settings.AvatarPath = _pendingAvatarPath;
        _settings.AvatarFrame = _pendingFrame;
        _avatar = _pendingAvatar;
        _settings.Save();

        // A tela de login mostra o nome e a foto que estão na lista de perfis.
        if (_profile is { } profile)
        {
            profile.Name = name;
            profile.AvatarPath = _pendingAvatarPath;
            profile.AvatarFrame = _pendingFrame;
            ProfileStore.Save();
        }

        RequestImageCleanup();

        UpdateAvatar();
        HideOverlay();
    }

    private void UpdateAvatar()
    {
        ProfileButton.Content = MakeAvatar(34, _settings.UserName, _avatar, _settings.AvatarFrame);
        ToolTip.SetTip(ProfileButton, string.IsNullOrWhiteSpace(_settings.UserName) ? "Perfil" : _settings.UserName);
    }

    // Círculo com a foto; sem foto, a inicial do nome; sem nome, um boneco.
    private static Border MakeAvatar(double size, string? name, Bitmap? image, ImageFrame? frame = null)
    {
        var circle = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2),
            ClipToBounds = true,
        };

        if (image is not null)
        {
            circle.Background = ImageFraming.Brush(image, frame, 1.0);
            return circle;
        }

        circle.Background = Brush.Parse("#E8B993");

        var trimmed = name?.Trim();
        if (!string.IsNullOrEmpty(trimmed))
        {
            circle.Child = new TextBlock
            {
                Text = char.ToUpper(trimmed[0], Pt).ToString(),
                FontSize = size * 0.42,
                FontWeight = FontWeight.Bold,
                Foreground = Brush.Parse("#2B1B0F"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }
        else
        {
            circle.Child = new ShapePath
            {
                Data = Geometry.Parse("M12,12c2.21,0,4-1.79,4-4s-1.79-4-4-4s-4,1.79-4,4S9.79,12,12,12z M12,14c-2.67,0-8,1.34-8,4v2h16v-2C20,15.34,14.67,14,12,14z"),
                Fill = Brush.Parse("#2B1B0F"),
                Width = size * 0.5,
                Height = size * 0.5,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }

        return circle;
    }

    // --- Configurações ---

    private void BuildSettingsNav()
    {
        for (var i = 0; i < SettingsSections.Length; i++)
        {
            var tile = MakeTile(SettingsSections[i].Title);
            var index = i;
            tile.Click += (_, _) => SelectSettingsSection(index);

            SettingsNav.Children.Add(tile);
            _settingsTiles.Add(tile);
        }

        SelectSettingsSection(Array.FindIndex(SettingsSections, s => s.Title == GeneralTitle));
    }

    private void SelectSettingsSection(int index)
    {
        for (var i = 0; i < _settingsTiles.Count; i++)
            SetSelected(_settingsTiles[i], i == index);

        var section = SettingsSections[index];

        GeneralPage.IsVisible = section.Title == GeneralTitle;
        AppearancePage.IsVisible = section.Title == AppearanceTitle;
        ShortcutsPage.IsVisible = section.Title == ShortcutsTitle;
        DataPage.IsVisible = section.Title == DataTitle;
        PlaceholderPage.IsVisible = !GeneralPage.IsVisible && !AppearancePage.IsVisible
                                    && !ShortcutsPage.IsVisible && !DataPage.IsVisible;
        SettingsSectionTitle.Text = section.Title;
        SettingsSectionBody.Text = section.Body;
    }

    private void OpenSettings() => ShowPanel(SettingsPanel, HideOverlay);

    // Liga os controles da página "Aparência" às configurações.
    private void InitAppearance()
    {
        // Valores iniciais primeiro; só depois os eventos, para não disparar na montagem.
        UseCardBgToggle.IsChecked = _settings.UseCardImageAsBackground;
        BlurSlider.Value = _settings.BackgroundBlur;
        BlurValueText.Text = BlurLabel(_settings.BackgroundBlur);
        Clock12Toggle.IsChecked = _settings.Use12HourClock;
        AmPmToggle.IsChecked = _settings.ShowAmPm;
        UpdateAmPmRow();
        WeatherToggle.IsChecked = _settings.ShowWeather;
        WeatherCityBox.Text = _settings.WeatherCity ?? string.Empty;
        WeatherCityPanel.IsEnabled = _settings.ShowWeather;
        UpdateWeatherPlace();
        DockZoomSlider.Value = _settings.DockZoom;
        DockZoomText.Text = ZoomLabel(_settings.DockZoom);
        UpdateBgPreview();

        UseCardBgToggle.IsCheckedChanged += (_, _) =>
        {
            _settings.UseCardImageAsBackground = UseCardBgToggle.IsChecked == true;
            _settings.Save();
            UpdateBackground();
        };

        BlurSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty) return;

            _settings.BackgroundBlur = BlurSlider.Value;
            BlurValueText.Text = BlurLabel(BlurSlider.Value);
            ScheduleBackgroundRefresh();
        };

        Clock12Toggle.IsCheckedChanged += (_, _) =>
        {
            _settings.Use12HourClock = Clock12Toggle.IsChecked == true;
            _settings.Save();
            UpdateAmPmRow();
            UpdateClock();
        };

        AmPmToggle.IsCheckedChanged += (_, _) =>
        {
            _settings.ShowAmPm = AmPmToggle.IsChecked == true;
            _settings.Save();
            UpdateClock();
        };

        WeatherToggle.IsCheckedChanged += (_, _) =>
        {
            _settings.ShowWeather = WeatherToggle.IsChecked == true;
            _settings.Save();
            WeatherCityPanel.IsEnabled = _settings.ShowWeather;
            _ = RefreshWeatherAsync(false);
        };

        WeatherCityApply.Click += (_, _) => ApplyWeatherCity();
        WeatherCityBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) ApplyWeatherCity();
        };
        WeatherService.Changed += UpdateWeatherPlace;
        _sessionCleanup.Add(() => WeatherService.Changed -= UpdateWeatherPlace);

        DockZoomSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty) return;

            _settings.DockZoom = DockZoomSlider.Value;
            DockZoomText.Text = ZoomLabel(DockZoomSlider.Value);
        };

        BgPick.Click += async (_, _) =>
        {
            var picked = await PickImageAsync("Escolher imagem de fundo", BgPreviewWidth);
            if (picked is not { } p) return;

            _settings.BackgroundImagePath = p.Path;
            _settings.Save();
            RequestImageCleanup();
            UpdateBgPreview();
            UpdateBackground();
        };

        BgRemove.Click += (_, _) =>
        {
            _settings.BackgroundImagePath = null;
            _settings.Save();
            RequestImageCleanup();
            UpdateBgPreview();
            UpdateBackground();
        };
    }

    private const int BgPreviewWidth = 480; // a miniatura nas configurações não precisa de mais que isso

    private void UpdateBgPreview()
    {
        var preview = ImageCache.Get(_settings.BackgroundImagePath, BgPreviewWidth);

        BgPreview.Background = preview is null
            ? Brush.Parse("#0D1110")
            : new ImageBrush { Source = preview, Stretch = Stretch.UniformToFill };
        BgRemove.IsEnabled = preview is not null;
    }

    // "Mostrar AM/PM" só faz sentido no relógio de 12 horas.
    private void UpdateAmPmRow()
    {
        AmPmRow.IsEnabled = _settings.Use12HourClock;
        AmPmRow.Opacity = _settings.Use12HourClock ? 1 : 0.45;
    }

    private static string BlurLabel(double value) => value < 0.5 ? "Sem desfoque" : $"{value:0}";

    private static string ZoomLabel(double value) =>
        value < 1.005 ? "Desligado" : $"{value.ToString("0.00", Pt)}×";

    // --- Clima ---

    private void ApplyWeatherCity()
    {
        _settings.WeatherCity = WeatherCityBox.Text?.Trim();
        _settings.Save();
        WeatherPlaceText.Text = "Procurando…";

        _ = RefreshWeatherAsync(true); // cidade nova: procura o local de novo
    }

    private async Task RefreshWeatherAsync(bool resolveAgain)
    {
        await WeatherService.RefreshAsync(_settings, resolveAgain);
        UpdateWeatherPlace();

        // Deu certo: volta a atualizar de 15 em 15 minutos. Falhou: tenta de novo logo (20 s, 40 s, 80 s...
        // até 15 min), em vez de ficar sem clima por um quarto de hora por causa de uma queda de rede.
        if (!_settings.ShowWeather || WeatherService.Text is not null)
        {
            _weatherFailures = 0;
            _weatherTimer.Interval = TimeSpan.FromMinutes(15);
        }
        else
        {
            _weatherFailures = Math.Min(_weatherFailures + 1, 6);
            _weatherTimer.Interval = TimeSpan.FromSeconds(Math.Min(900, 20 * Math.Pow(2, _weatherFailures - 1)));
        }
    }

    private void UpdateWeatherPlace()
    {
        if (!_settings.ShowWeather)
        {
            WeatherPlaceText.Text = string.Empty;
            return;
        }

        if (WeatherService.Text is not null)
            WeatherPlaceText.Text = string.IsNullOrEmpty(_settings.WeatherPlace) ? string.Empty : $"Local: {_settings.WeatherPlace}";
        else if (WeatherService.Error is { } error)
            WeatherPlaceText.Text = $"Clima indisponível: {error}.";
        else
            WeatherPlaceText.Text = "Procurando o clima…";
    }

    // ---------- Lembretes e avisos ----------

    private IEnumerable<(CardInfo Card, CalendarData Calendar)> AllCalendars()
    {
        foreach (var tab in _tabs)
        {
            foreach (var card in tab.Cards)
            {
                yield return (card, card.Calendar);

                foreach (var block in card.Blocks)
                {
                    if (block.Kind == BlockKind.Calendar && block.Calendar is not null)
                        yield return (card, block.Calendar);
                }
            }
        }
    }

    // Avisa dos lembretes de hoje que ainda não foram marcados como feitos (uma vez por execução).
    private void CheckReminders()
    {
        if (_loginActive) return; // trancado: os lembretes (com os títulos dos cartões) esperam o login

        var today = DateOnly.FromDateTime(DateTime.Today);

        foreach (var (card, calendar) in AllCalendars().ToList())
        {
            if (!calendar.Reminders.TryGetValue(today, out var text) || string.IsNullOrWhiteSpace(text)) continue;
            if (calendar.Days.Contains(today)) continue; // checkbox marcado = já feito
            if (!_announced.Add((calendar, today, text))) continue;

            ShowToast($"Lembrete de hoje · {card.Title}", text);
        }
    }

    /// <summary>Aviso no canto. Devolve a ação que fecha o aviso; onClosed roda quando ele fecha (clique ou tempo).</summary>
    private Action ShowToast(string title, string message, int seconds = 9, Action? onClosed = null)
    {
        var body = new StackPanel { Spacing = 3 };
        body.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brush.Parse("#E8B993"),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        body.Children.Add(new TextBlock
        {
            Text = message,
            FontSize = 13,
            Foreground = Brush.Parse("#EDE9E0"),
            TextWrapping = TextWrapping.Wrap,
        });

        var toast = new Border
        {
            Background = Brush.Parse("#161B19"),
            BorderBrush = OutlineFor(_settings).Subtle, // contorno (Aparência > Contorno)
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(16, 12),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = body,
        };

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Math.Max(1, seconds)) };
        var closed = false;

        void Dismiss()
        {
            if (closed) return;
            closed = true;

            timer.Stop();
            ToastHost.Children.Remove(toast);
            onClosed?.Invoke();
        }

        timer.Tick += (_, _) => Dismiss();
        toast.PointerPressed += (_, _) => Dismiss(); // clicar fecha

        while (ToastHost.Children.Count >= 4)
            ToastHost.Children.RemoveAt(0);

        ToastHost.Children.Add(toast);
        timer.Start();
        return Dismiss;
    }

    // ---------- Ações ----------

    private async Task CreateTabAsync()
    {
        var item = await AskAsync("Nova aba", "Nome da aba", pickType: false);
        if (item is null) return;

        _tabs.Add(new TabInfo(item.Name));
        _tabIndex = _tabs.Count - 1;
        BuildTabs();
        SwitchChrome();
        AnimateCardChange(0);
        RecordNav();
    }

    private async Task CreateCardAsync()
    {
        var item = await AskAsync($"Novo cartão em “{Current.Name}”", "Título do cartão", pickType: true);
        if (item is null) return;

        var total = _tabs.Sum(t => t.Cards.Count);
        var (from, to) = Palette[total % Palette.Length];
        Current.Cards.Add(new CardInfo(item.Name, item.Type, from, to));
        Current.CardIndex = Current.Cards.Count - 1;
        AnimateCardChange(+1);
        RecordNav();
    }

    private async Task DeleteCardAsync()
    {
        var card = CurrentCard;
        if (card is null) return;

        var confirmed = await ConfirmAsync($"Excluir o cartão “{card.Title}”?", "Isso não pode ser desfeito.");
        if (!confirmed) return;

        Current.Cards.Remove(card);
        Current.CardIndex = Math.Clamp(Current.CardIndex, 0, Math.Max(0, Current.Cards.Count - 1));
        AnimateCardChange(0);
    }

    private async Task DeleteCurrentTabAsync()
    {
        if (Current == _homeTab)
        {
            ShowToast("Aba Início", "A aba Início não pode ser excluída.");
            return;
        }

        await DeleteTabAsync(Current);
    }

    private async Task DeleteTabAsync(TabInfo tab)
    {
        if (tab == _homeTab) return;

        var count = tab.Cards.Count;
        var message = count switch
        {
            0 => "Isso não pode ser desfeito.",
            1 => "O cartão desta aba será excluído junto. Isso não pode ser desfeito.",
            _ => $"Os {count} cartões desta aba serão excluídos junto. Isso não pode ser desfeito.",
        };

        var confirmed = await ConfirmAsync($"Excluir a aba “{tab.Name}”?", message);
        if (!confirmed) return;

        var selected = Current;
        var oldIndex = _tabIndex;
        _tabs.Remove(tab);

        _tabIndex = selected == tab
            ? Math.Clamp(oldIndex - 1, 0, _tabs.Count - 1)
            : _tabs.IndexOf(selected);

        BuildTabs();
        SwitchChrome();
        AnimateCardChange(0);
    }

    private void MoveCard(int step)
    {
        var count = Current.Cards.Count;
        if (count < 2) return;

        Current.CardIndex = (Current.CardIndex + step + count) % count;
        AnimateCardChange(step);
        RecordNav();
    }

    private void SelectTab(int index)
    {
        if (index == _tabIndex) return;

        _tabIndex = index;
        SwitchChrome();
        AnimateCardChange(0);
        RecordNav();
    }

    // Parte que muda na hora ao trocar de aba (título e destaque); o cartão troca com animação.
    private void SwitchChrome()
    {
        TabTitle.Text = Current.Name;
        UpdateTabSelection();
    }

    // ---------- Interface ----------

    private void UpdateClock()
    {
        var now = DateTime.Now;

        string time;
        if (_settings.Use12HourClock)
        {
            time = now.ToString("h:mm", CultureInfo.InvariantCulture);
            if (_settings.ShowAmPm) time += now.Hour < 12 ? " AM" : " PM";
        }
        else
        {
            time = now.ToString("HH:mm", Pt);
        }

        ClockText.Text = time;

        // O clima fica na mesma linha da data (some sozinho se estiver desligado ou indisponível).
        var date = now.ToString("dddd, d 'de' MMMM", Pt);
        var weather = _settings.ShowWeather ? WeatherService.Text : null;
        DateText.Text = weather is null ? date : $"{date}  ·  {weather}";

        // Modo de repouso: hora, data e clima em linhas separadas (cada uma pode ser selecionada e copiada).
        RestTime.Text = time;
        RestDate.Text = date;
        RestWeather.Text = weather ?? string.Empty;
        RestWeather.IsVisible = weather is not null;
    }

    private void Refresh()
    {
        TabTitle.Text = Current.Name;

        var count = Current.Cards.Count;
        if (Current.CardIndex >= count) Current.CardIndex = Math.Max(0, count - 1);

        var card = CurrentCard;
        var hasCards = card is not null;

        EmptyText.IsVisible = !hasCards;
        CardTitle.IsVisible = hasCards;
        TypeChip.IsVisible = hasCards;
        CardShade.IsVisible = card?.Image is not null;
        PrevButton.IsVisible = count > 1;
        NextButton.IsVisible = count > 1;
        CardBorder.Cursor = new Cursor(hasCards ? StandardCursorType.Hand : StandardCursorType.Arrow);
        CardBorder.ContextMenu = hasCards ? _cardMenu : null;

        if (card is not null)
        {
            CardTitle.Text = card.Title;
            TypeChipText.Text = TypeName(card.Type);
            CardBorder.Background = CardBackground(card, card.Image);
        }
        else
        {
            CardBorder.Background = Brush.Parse("#121715");
        }

        BuildDots();
        UpdateTabSelection();
        UpdateBackground();
        PrefetchNeighbors();
    }

    private void BuildDots()
    {
        Dots.Children.Clear();

        for (var i = 0; i < Current.Cards.Count; i++)
        {
            var active = i == Current.CardIndex;
            Dots.Children.Add(new Border
            {
                Width = active ? 18 : 6,
                Height = 6,
                CornerRadius = new CornerRadius(3),
                Background = Brush.Parse(active ? "#D8D4CA" : "#3A403D"),
            });
        }
    }

    // Menu de botão direito do cartão: Editar / Excluir.
    private void BuildCardMenu()
    {
        var edit = new MenuItem { Header = "Editar…" };
        edit.Click += (_, _) =>
        {
            var card = CurrentCard;
            if (card is not null) OpenEdit(card);
        };

        var delete = new MenuItem { Header = "Excluir", Foreground = Brush.Parse("#E5736B") };
        delete.Click += async (_, _) => await DeleteCardAsync();

        _cardMenu = new ContextMenu();
        _cardMenu.Items.Add(edit);
        _cardMenu.Items.Add(delete);
    }

    // Só recria os botões quando a lista de abas muda; trocar de aba apenas
    // muda o destaque (UpdateTabSelection), para o zoom não "piscar" no clique.
    private void BuildTabs()
    {
        TabsPanel.Children.Clear();
        _tabButtons.Clear();
        _tabScales.Clear();
        _tabMoves.Clear();
        _tailMove.X = 0;

        for (var i = 0; i < _tabs.Count; i++)
        {
            var tab = _tabs[i];

            var scale = new ScaleTransform(1, 1);
            var move = new TranslateTransform();

            var button = new Button
            {
                Content = new TextBlock
                {
                    Text = tab.Name,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
                // Cresce para cima, com a base fixa, como no dock do macOS.
                RenderTransformOrigin = new RelativePoint(0.5, 1, RelativeUnit.Relative),
                RenderTransform = new TransformGroup { Children = { scale, move } },
            };
            button.Classes.Add("tab");

            var index = i;
            button.Click += (_, _) => SelectTab(index);

            // Botão direito: por enquanto só "Excluir" (a aba Início não pode ser excluída).
            var delete = new MenuItem
            {
                Header = "Excluir",
                IsEnabled = tab != _homeTab,
                Foreground = Brush.Parse("#E5736B"),
            };
            delete.Click += async (_, _) => await DeleteTabAsync(tab);

            var menu = new ContextMenu();
            menu.Items.Add(delete);
            button.ContextMenu = menu;

            TabsPanel.Children.Add(button);
            _tabButtons.Add(button);
            _tabScales.Add(scale);
            _tabMoves.Add(move);
        }
    }

    private void UpdateTabSelection()
    {
        for (var i = 0; i < _tabButtons.Count; i++)
            SetSelected(_tabButtons[i], i == _tabIndex);
    }

    private static void SetSelected(Button button, bool selected)
    {
        var classes = button.Classes;
        if (selected)
        {
            if (!classes.Contains("selected")) classes.Add("selected");
        }
        else
        {
            classes.Remove("selected");
        }
    }

    // Opção selecionável (tipo do cartão, categoria das configurações).
    private static Button MakeTile(string title, string? hint = null)
    {
        var stack = new StackPanel { Spacing = 2 };
        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
        });

        if (!string.IsNullOrEmpty(hint))
        {
            stack.Children.Add(new TextBlock
            {
                Text = hint,
                FontSize = 11,
                Foreground = Brush.Parse("#9AA29E"),
                TextWrapping = TextWrapping.Wrap,
            });
        }

        var button = new Button { Content = stack };
        button.Classes.Add("tile");
        return button;
    }

    // ---------- Troca de cartão com animação ----------

    private void ResetCardVisual()
    {
        _cardTween?.Cancel();
        CardBorder.Opacity = 1;
        _cardMove.X = 0;
    }

    /// <summary>
    /// O cartão atual desliza e some, o conteúdo é trocado no meio e o novo desliza para o lugar.
    /// dir = +1 (próximo, entra pela direita), -1 (anterior, entra pela esquerda), 0 (só fade).
    /// O fundo troca com fade cruzado ao mesmo tempo.
    /// </summary>
    private void AnimateCardChange(int dir)
    {
        _cardTween?.Cancel();
        UpdateBackground();
        BuildDots();

        const double slide = 80;
        var startOpacity = CardBorder.Opacity;
        var startX = _cardMove.X;

        _cardTween = Tween.Run(160, t =>
        {
            var e = Tween.In(t);
            CardBorder.Opacity = startOpacity * (1 - e);
            _cardMove.X = startX - dir * slide * e;
        }, () =>
        {
            Refresh();

            _cardTween = Tween.Run(300, t =>
            {
                var e = Tween.Out(t);
                CardBorder.Opacity = e;
                _cardMove.X = dir * slide * (1 - e);
            });
        });
    }

    // ---------- Interior do cartão ----------
    // A imagem do cartão se expande até virar a faixa do topo do interior (sem esticar: ela só é
    // "recortada" cada vez mais, como numa janela que muda de formato). Sem imagem, o degradê faz o mesmo.

    private double BannerHeight(CardInfo card) => _titleBarHeight + (card.Image is null ? 130 : 230);

    private Rect CardRect()
    {
        var point = CardBorder.TranslatePoint(new Point(0, 0), Root) ?? new Point(0, 0);
        return new Rect(point.X, point.Y, CardBorder.Bounds.Width, CardBorder.Bounds.Height);
    }

    private void SetShell(Rect from, Rect to, double k, double radiusFrom, double radiusTo)
    {
        // k = 0 → em "from"; k = 1 → em "to".
        InteriorShell.Margin = new Thickness(Tween.Lerp(from.X, to.X, k), Tween.Lerp(from.Y, to.Y, k), 0, 0);
        InteriorShell.Width = Math.Max(1, Tween.Lerp(from.Width, to.Width, k));
        InteriorShell.Height = Math.Max(1, Tween.Lerp(from.Height, to.Height, k));
        InteriorShell.CornerRadius = new CornerRadius(Tween.Lerp(radiusFrom, radiusTo, k));
    }

    private void PrepareShell(CardInfo card)
    {
        InteriorShell.Background = CardBackground(card, card.Image);
        ShellShade.IsVisible = card.Image is not null;
        ShellTitle.Text = card.Title;
    }

    private void OpenInterior()
    {
        var card = CurrentCard;
        if (card is null || _interiorOpen) return;
        _interiorOpen = true;
        RecordNav();

        ResetCardVisual();
        _interiorTween?.Cancel();

        PopulateInterior(card);
        SetInteriorVisual(1, 0);
        InteriorBanner.Opacity = 0; // durante a abertura, a "casca" faz o papel da faixa

        PrepareShell(card);
        var from = CardRect();
        var to = new Rect(0, 0, Math.Max(1, Root.Bounds.Width), BannerHeight(card));

        InteriorShell.IsVisible = true;
        InteriorDim.Opacity = 0;
        InteriorPage.Opacity = 0;
        Interior.IsVisible = true;

        _interiorTween = Tween.Run(520, t =>
        {
            var e = Tween.InOut(t);
            SetShell(from, to, e, 20, 0);
            ShellOverlay.Opacity = 1 - Math.Clamp(t / 0.3, 0, 1); // título e sombra do cartão somem primeiro
            InteriorDim.Opacity = e;
            MainView.Opacity = 1 - Math.Clamp(t / 0.7, 0, 1);
            InteriorPage.Opacity = Math.Clamp((t - 0.55) / 0.45, 0, 1); // o conteúdo aparece no final
        }, () =>
        {
            InteriorBanner.Opacity = 1; // a faixa real assume exatamente onde a casca terminou
            InteriorShell.IsVisible = false;
            InteriorDim.Opacity = 1;
            InteriorPage.Opacity = 1;
            MainView.Opacity = 0;
            MainView.IsHitTestVisible = false;
        });
    }

    private void CloseInterior()
    {
        if (!_interiorOpen) return;
        _interiorOpen = false;
        ForgetSearchReturn(); // fechou o cartão: a volta guardada pela busca rápida não vale mais
        RecordNav();

        _interiorTween?.Cancel();
        ResetCardVisual();

        var card = CurrentCard;
        if (card is null)
        {
            FinishClosingInterior();
            return;
        }

        PrepareShell(card);

        // Se a abertura ainda estava em andamento, parte de onde a imagem estava.
        var from = InteriorShell.IsVisible
            ? new Rect(InteriorShell.Margin.Left, InteriorShell.Margin.Top, InteriorShell.Width, InteriorShell.Height)
            : new Rect(0, 0, Math.Max(1, Root.Bounds.Width), InteriorBannerHost.Bounds.Height);
        var to = CardRect();

        InteriorBanner.Opacity = 0;
        InteriorShell.IsVisible = true;
        MainView.IsHitTestVisible = true;

        _interiorTween = Tween.Run(420, t =>
        {
            var e = Tween.InOut(t);
            SetShell(from, to, e, 0, 20);
            ShellOverlay.Opacity = Math.Clamp((t - 0.6) / 0.4, 0, 1); // título volta no final
            InteriorDim.Opacity = 1 - e;
            MainView.Opacity = Math.Clamp((t - 0.25) / 0.75, 0, 1);
            InteriorPage.Opacity = 1 - Math.Clamp(t / 0.3, 0, 1); // o conteúdo some primeiro
        }, FinishClosingInterior);
    }

    private void FinishClosingInterior()
    {
        InteriorShell.IsVisible = false;
        Interior.IsVisible = false;
        InteriorPage.Opacity = 0;
        InteriorDim.Opacity = 0;
        InteriorBanner.Opacity = 1;
        InteriorBody.Child = null;
        MainView.Opacity = 1;
        MainView.IsHitTestVisible = true;
    }

    // Setas dentro do cartão: troca para o cartão vizinho sem sair da tela interna.
    private void NavigateInterior(int step)
    {
        var count = Current.Cards.Count;
        if (!_interiorOpen || count < 2) return;

        Current.CardIndex = (Current.CardIndex + step + count) % count;
        RecordNav();
        TransitionInterior(step);
    }

    // Troca o conteúdo do interior com uma animação curta (o carrossel de trás e o fundo já passam para o cartão atual).
    private void TransitionInterior(int step)
    {
        Refresh(); // atualiza o carrossel de trás e faz o fundo trocar com fade

        _interiorTween?.Cancel();

        const double slide = 70;
        _interiorTween = Tween.Run(150, t =>
        {
            var e = Tween.In(t);
            SetInteriorVisual(1 - e, -step * slide * e);
        }, () =>
        {
            var card = CurrentCard;
            if (card is not null) PopulateInterior(card);

            _interiorTween = Tween.Run(280, t =>
            {
                var e = Tween.Out(t);
                SetInteriorVisual(e, step * slide * (1 - e));
            });
        });
    }

    private void SetInteriorVisual(double opacity, double x)
    {
        InteriorBannerLayer.Opacity = opacity;
        InteriorBody.Opacity = opacity;
        _bannerMove.X = x;
        _bodyMove.X = x;
    }

    private void PopulateInterior(CardInfo card)
    {
        InteriorTitle.Text = card.Title;
        InteriorChipText.Text = TypeName(card.Type);

        // Com imagem, ela fica em cima (faixa maior); sem imagem, uma faixa menor com o degradê do cartão.
        InteriorBannerHost.Height = BannerHeight(card);
        InteriorBanner.Background = CardBackground(card, card.Image);

        var many = Current.Cards.Count > 1;
        InteriorPrev.IsVisible = many;
        InteriorNext.IsVisible = many;
        InteriorTitle.Margin = new Thickness(40, 0, many ? 40 + 44 + 10 + 44 + 24 : 40, 18); // não passa por baixo das setas

        InteriorBody.Child = BuildBody(card);
    }

    private static Control BuildBody(CardInfo card) => card.Type switch
    {
        CardType.Tasks => BuildTasksPage(card),
        CardType.Notes => BuildNotesPage(card),
        CardType.Mixed => new MixedView(card.Blocks),
        _ => new TextBlock { Text = "Em breve" },
    };

    // Tarefas: lista à esquerda, calendário com checkboxes e lembretes à direita.
    // O calendário fica com a maior parte (3 de 5 partes da largura) e cresce com a janela, inclusive na altura:
    // em tela cheia os dias ficam grandes. A lista ocupa a própria coluna inteira, alinhada à esquerda
    // (antes ela tinha largura máxima e ficava solta no meio da coluna em telas grandes).
    private static Control BuildTasksPage(CardInfo card)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions
            {
                new ColumnDefinition(2, GridUnitType.Star) { MinWidth = 240 },
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(3, GridUnitType.Star) { MinWidth = 440 },
            },
        };

        var list = new ScrollViewer
        {
            Content = new TaskListView(card.Tasks) { HorizontalAlignment = HorizontalAlignment.Stretch },
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        var divider = new Border
        {
            Width = 1,
            Margin = new Thickness(28, 4),
            Background = Brush.Parse("#232927"),
        };
        Grid.SetColumn(divider, 1);

        // O calendário preenche a coluna (largura e altura); a coluna rola se a janela for baixa demais.
        var calendar = new ScrollViewer
        {
            Content = new CalendarView(card.Calendar, fill: true),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        Grid.SetColumn(calendar, 2);

        grid.Children.Add(list);
        grid.Children.Add(divider);
        grid.Children.Add(calendar);
        return grid;
    }

    // Anotação: um campo grande para escrever.
    private static Control BuildNotesPage(CardInfo card)
    {
        var box = new TextBox
        {
            Text = card.Note,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Watermark = "Escreva aqui…",
            FontSize = 16,
            Padding = new Thickness(22),
            VerticalContentAlignment = VerticalAlignment.Top,
        };
        box.Classes.Add("plain");
        Ui.OnText(box, text => card.Note = text);

        return new Border
        {
            Child = box,
            CornerRadius = new CornerRadius(16),
            Background = Brush.Parse("#121715"),
            BorderBrush = Brush.Parse("#232927"),
            BorderThickness = new Thickness(1),
        };
    }

    // ---------- Zoom estilo dock do macOS ----------

    /// <summary>
    /// Um passo da animação: aproxima a escala de cada aba da escala-alvo (maior perto do
    /// mouse), empurra as vizinhas para não se sobreporem e mantém a aba sob o mouse no lugar.
    /// As posições vêm do layout normal (Bounds), então o efeito não gera "efeito mola".
    /// </summary>
    private void StepDock()
    {
        var n = _tabButtons.Count;
        if (n == 0)
        {
            _dockTimer.Stop();
            return;
        }

        var extraScale = _settings.AnimationsOff ? 0 : _settings.DockZoom - 1; // 0 = efeito desligado

        var centers = new double[n];
        var extras = new double[n];
        var settled = true;

        for (var i = 0; i < n; i++)
        {
            var bounds = _tabButtons[i].Bounds;
            centers[i] = bounds.X + bounds.Width / 2;

            var goal = 1.0;
            if (_dockInside)
            {
                var distance = Math.Abs(_dockPointerX - centers[i]);
                if (distance < DockRadius)
                    goal += extraScale * 0.5 * (1 + Math.Cos(Math.PI * distance / DockRadius));
            }

            var current = _tabScales[i].ScaleX;
            var next = current + (goal - current) * DockEasing;
            if (Math.Abs(goal - next) < 0.003) next = goal;
            else settled = false;

            _tabScales[i].ScaleX = next;
            _tabScales[i].ScaleY = next;
            extras[i] = bounds.Width * (next - 1);
        }

        // Deslocamento de cada aba: soma do que as anteriores cresceram + metade do próprio crescimento.
        var shifts = new double[n];
        var running = 0.0;
        for (var i = 0; i < n; i++)
        {
            shifts[i] = running + extras[i] / 2;
            running += extras[i];
        }

        // Âncora: onde o ponto sob o mouse foi parar, para compensar e mantê-lo parado.
        var px = _dockPointerX;
        double mapped;
        if (px <= centers[0])
        {
            mapped = px + shifts[0];
        }
        else if (px >= centers[n - 1])
        {
            mapped = px + shifts[n - 1];
        }
        else
        {
            var a = 0;
            while (a < n - 2 && px >= centers[a + 1]) a++;

            var start = centers[a] + shifts[a];
            var end = centers[a + 1] + shifts[a + 1];
            var span = centers[a + 1] - centers[a];
            var t = span > 0 ? (px - centers[a]) / span : 0;
            mapped = start + t * (end - start);
        }

        var anchor = px - mapped;

        for (var i = 0; i < n; i++)
            _tabMoves[i].X = shifts[i] + anchor;

        // "+ Aba", "+ Cartão", "+ Relógio" e os relógios acompanham o que foi empurrado para a direita.
        _tailMove.X = running + anchor;

        if (settled) _dockTimer.Stop();
    }
}
