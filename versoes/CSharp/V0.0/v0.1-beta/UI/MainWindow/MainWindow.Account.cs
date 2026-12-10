using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace NanoLeaf;

// Perfis e tela de login.
// A tela de login aparece sempre ao abrir o app: um perfil por vez (← → trocam), "+ Novo perfil" cria outro.
// Cada perfil tem a própria pasta de dados; a senha (opcional) protege a entrada, mas não criptografa os dados
// (só os diários com senha são criptografados). Trocar de perfil abre uma janela nova na tela de login e fecha esta,
// assim nada do perfil anterior fica na memória.
public partial class MainWindow
{
    private sealed record LoginForm(string Password, string? Reset);

    private sealed record NewProfileForm(string Name, string Password, string? Reset, string? PhotoPath);

    // ---------- Sessão ----------

    private ProfileInfo? _profile;          // perfil que entrou nesta janela
    private string _dataDir = string.Empty;  // pasta de dados dele (todas as gravações desta janela vão só para lá)
    private bool _sessionStarted;
    private bool _sessionEnded;
    private bool _discardOnClose;            // perfil excluído: não grava nada ao fechar
    private readonly List<Action> _sessionCleanup = new();

    private bool SessionLive => _sessionStarted && !_sessionEnded;

    private string DataFile(string name) => Path.Combine(_dataDir, name);

    // ---------- Tela de login ----------

    private bool _loginActive;              // a tela de login está na tela: o resto do app fica bloqueado
    private bool _loginBusy;
    private int _loginIndex;
    private TaskCompletionSource<LoginForm?>? _loginFormTcs;

    // Relógio e fundo (Aparência > Fundo da tela de login, de cada perfil)
    private readonly DispatcherTimer _loginClockTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _loginSlideTimer = new() { Interval = TimeSpan.FromSeconds(12) };
    private Image _loginFront = null!;
    private Image _loginBack = null!;
    private TweenHandle? _loginFade;
    private readonly List<Bitmap> _loginImages = new();
    private int _loginImageIndex;
    private int _loginToken;                 // muda a cada troca de perfil: carregamentos atrasados são ignorados
    private AppSettings? _loginClockSettings; // configurações do perfil selecionado (relógio de 12/24 h etc.)

    // Novo perfil
    private TaskCompletionSource<NewProfileForm?>? _newProfileTcs;
    private string? _newProfilePhoto;        // arquivo original escolhido (é copiado só ao criar)
    private Bitmap? _newProfileBitmap;

    private ProfileInfo? LoginSelected =>
        ProfileStore.Profiles.Count == 0
            ? null
            : ProfileStore.Profiles[Math.Clamp(_loginIndex, 0, ProfileStore.Profiles.Count - 1)];

    private void InitAccount()
    {
        _loginFront = LoginImageA;
        _loginBack = LoginImageB;

        LoginPrev.Content = Ui.Chevron(true, 14, 2.2, "#E8E6E1");
        LoginNext.Content = Ui.Chevron(false, 14, 2.2, "#E8E6E1");
        LoginPrev.Click += (_, _) => MoveLogin(-1);
        LoginNext.Click += (_, _) => MoveLogin(+1);

        LoginEnter.Click += async (_, _) =>
        {
            if (ProfileStore.Profiles.Count == 0) await CreateProfileAsync(); // primeira vez: "Criar perfil"
            else await TryLoginAsync();
        };
        LoginForgot.Click += async (_, _) => await ForgotLoginAsync();
        var plus = Ui.Plus(12, 2, "#E8E6E1");
        plus.VerticalAlignment = VerticalAlignment.Center;
        LoginNewProfile.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                plus,
                new TextBlock { Text = "Novo perfil", VerticalAlignment = VerticalAlignment.Center },
            },
        };
        LoginNewProfile.Click += async (_, _) => await CreateProfileAsync();
        Ui.Hook(LoginBox, e =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            _ = TryLoginAsync();
        });
        Ui.OnText(LoginBox, _ => LoginError.IsVisible = false);

        _loginClockTimer.Tick += (_, _) => UpdateLoginClock();
        _loginSlideTimer.Tick += (_, _) => NextLoginImage();

        // Painel de definir senha
        LoginPanelCancel.Click += (_, _) => CloseLoginForm(null);
        LoginPanelOk.Click += (_, _) => ConfirmLoginForm();

        foreach (var box in new[] { LoginPwBox, LoginPwConfirm, LoginResetBox, LoginResetConfirm })
            Ui.Hook(box, e =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                ConfirmLoginForm();
            });

        Ui.OnText(LoginPwBox, text =>
        {
            LoginPwConfirm.IsVisible = text.Length > 0;
            if (text.Length == 0) LoginPwConfirm.Text = string.Empty;
            LoginResetSection.IsVisible = text.Length > 0;
            LoginPanelError.IsVisible = false;
        });

        Ui.OnText(LoginResetBox, text =>
        {
            LoginResetConfirm.IsVisible = text.Length > 0;
            if (text.Length == 0) LoginResetConfirm.Text = string.Empty;
            LoginPanelError.IsVisible = false;
        });

        // Painel de novo perfil
        NewProfileCancel.Click += (_, _) => CloseNewProfile(null);
        NewProfileCreate.Click += (_, _) => ConfirmNewProfile();
        NewProfilePickPhoto.Click += async (_, _) => await PickNewProfilePhotoAsync();
        NewProfileRemovePhoto.Click += (_, _) =>
        {
            _newProfilePhoto = null;
            _newProfileBitmap = null;
            UpdateNewProfilePreview();
        };

        foreach (var box in new[] { NewProfileName, NewProfilePw, NewProfilePwConfirm, NewProfileReset, NewProfileResetConfirm })
            Ui.Hook(box, e =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                ConfirmNewProfile();
            });

        Ui.OnText(NewProfileName, _ =>
        {
            UpdateNewProfilePreview();
            NewProfileError.IsVisible = false;
        });

        Ui.OnText(NewProfilePw, text =>
        {
            NewProfilePwConfirm.IsVisible = text.Length > 0;
            if (text.Length == 0) NewProfilePwConfirm.Text = string.Empty;
            NewProfileResetSection.IsVisible = text.Length > 0;
            NewProfileError.IsVisible = false;
        });

        Ui.OnText(NewProfileReset, text =>
        {
            NewProfileResetConfirm.IsVisible = text.Length > 0;
            if (text.Length == 0) NewProfileResetConfirm.Text = string.Empty;
            NewProfileError.IsVisible = false;
        });
    }

    // ---------- Mostrar a tela de login ----------

    private void ShowLogin()
    {
        if (_sessionStarted) return;

        _loginActive = true;
        MainView.IsVisible = false; // nada da tela principal fica por baixo (nem desenhado)
        LoginLayer.Opacity = 1;
        LoginLayer.IsVisible = true;

        var last = ProfileStore.Profiles.FindIndex(p => p.Id == ProfileStore.LastProfile);
        _loginIndex = Math.Max(0, last);
        ShowLoginProfile();

        if (ProfileStore.Recovered)
            ShowLoginError("A lista de perfis estava danificada e foi refeita a partir das pastas de dados. As senhas de login precisam ser definidas de novo (os diários com senha continuam com as senhas deles).");

        _loginClockTimer.Start();

        // Primeira vez (nenhum perfil ainda): já abre o painel de criar.
        if (ProfileStore.Profiles.Count == 0)
            Dispatcher.UIThread.Post(() => _ = CreateProfileAsync());
    }

    // ---------- Carrossel de perfis na tela de login ----------
    // O perfil atual fica no meio, dentro de um anel fixo; o anterior e o próximo aparecem menores e apagados dos
    // lados. Clique num vizinho, use ← → ou as setas: o carrossel desliza até o perfil. (A ordem dos perfis muda
    // arrastando as fotos na doca de baixo.)

    private sealed record LoginItem(Border View, ScaleTransform Scale, TranslateTransform Move);

    private readonly List<LoginItem> _loginItems = new(); // uma foto por perfil, na ordem da lista
    private double _loginPos;                             // posição do carrossel: índice do perfil (fracionado no meio do deslize)
    private int _loginTarget = -1;                        // perfil para onde o carrossel está deslizando (-1: parado)
    private int _loginGlideFrom;                          // perfil de onde o deslize começou
    private TweenHandle? _loginGlide;
    private bool _loginShownValid;                        // nome, senha e fundo já mostram _loginShownId?
    private string? _loginShownId;

    private TweenHandle? _loginFontFade;
    private string? _loginFontValue;                      // fonte do perfil mostrado (a tela de login usa a fonte de cada perfil)
    private bool _loginFontApplied;
    private string? _loginBackgroundKey;                  // fundo que está na tela agora (não recarrega se for o mesmo)

    private const double LoginSpacing = 108;              // distância entre o perfil do meio e os vizinhos
    private const double LoginAvatarSize = 96;

    /// <summary>Monta a tela de login de novo, já parada no perfil selecionado (sem animação).</summary>
    private void ShowLoginProfile()
    {
        _loginGlide?.Cancel();
        _loginTarget = -1;

        BuildLoginCarousel();
        UpdateLoginArrows();

        var count = ProfileStore.Profiles.Count;
        _loginIndex = Math.Clamp(_loginIndex, 0, Math.Max(0, count - 1));
        _loginPos = _loginIndex;
        LayoutLoginCarousel();

        _loginShownValid = false;
        SelectLoginProfile(_loginIndex);
        ShowLoginFields(1);
        FocusLoginField();
    }

    private void UpdateLoginArrows()
    {
        var several = ProfileStore.Profiles.Count > 1;

        // As setas ficam no lugar (sem mudar o layout) mesmo quando só há um perfil.
        foreach (var arrow in new[] { LoginPrev, LoginNext })
        {
            arrow.Opacity = several ? 1 : 0;
            arrow.IsHitTestVisible = several;
        }

        LoginHint.IsVisible = several;
    }

    // Uma foto por perfil (sem perfis: uma foto vazia no meio, só para o anel não ficar sozinho).
    private void BuildLoginCarousel()
    {
        foreach (var item in _loginItems) LoginCarousel.Children.Remove(item.View);
        _loginItems.Clear();

        if (ProfileStore.Profiles.Count == 0)
        {
            AddLoginItem(MakeAvatar(LoginAvatarSize, null, null), -1);
            return;
        }

        for (var i = 0; i < ProfileStore.Profiles.Count; i++)
        {
            var profile = ProfileStore.Profiles[i];
            var bitmap = ImageCache.Get(profile.AvatarPath, ImageCache.AvatarWidth);
            AddLoginItem(MakeAvatar(LoginAvatarSize, profile.Name, bitmap, profile.AvatarFrame), i);
        }
    }

    private void AddLoginItem(Border view, int index)
    {
        var scale = new ScaleTransform(1, 1);
        var move = new TranslateTransform();

        view.HorizontalAlignment = HorizontalAlignment.Center;
        view.VerticalAlignment = VerticalAlignment.Center;
        view.RenderTransform = new TransformGroup { Children = { scale, move } };

        // Clique numa foto vizinha: o carrossel desliza até ela.
        if (index >= 0)
        {
            view.Cursor = new Cursor(StandardCursorType.Hand);
            view.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(view).Properties.IsLeftButtonPressed || _loginBusy || !_loginActive) return;
                e.Handled = true;

                if (index != _loginIndex || _loginTarget >= 0) GlideLogin(index);
                else FocusLoginField();
            };
        }

        _loginItems.Add(new LoginItem(view, scale, move));
        LoginCarousel.Children.Add(view);
    }

    // Posiciona as fotos conforme _loginPos: no meio, grande e opaca; o anterior e o próximo menores e apagados;
    // os de mais longe somem (só aparecem enquanto deslizam para perto).
    private void LayoutLoginCarousel()
    {
        for (var i = 0; i < _loginItems.Count; i++)
        {
            var item = _loginItems[i];
            var offset = i - _loginPos;
            var d = Math.Abs(offset);

            double scale, x, opacity;
            if (d <= 1)
            {
                scale = Tween.Lerp(1, 0.56, d);
                x = d * LoginSpacing;
                opacity = Tween.Lerp(1, 0.55, d);
            }
            else
            {
                scale = Tween.Lerp(0.56, 0.42, Math.Min(d - 1, 1));
                x = LoginSpacing + Math.Min(d - 1, 1) * LoginSpacing * 0.5;
                opacity = Math.Max(0, 0.55 * (1 - (d - 1) / 0.6));
            }

            item.Scale.ScaleX = scale;
            item.Scale.ScaleY = scale;
            item.Move.X = Math.Sign(offset) * x;
            item.View.Opacity = opacity;
            item.View.IsVisible = opacity > 0.01;
            item.View.ZIndex = 500 - (int)Math.Round(d * 100); // a do meio fica por cima
        }

        // O anel fica mais fraco enquanto nenhuma foto está bem no meio.
        var frac = Math.Abs(_loginPos - Math.Round(_loginPos));
        LoginCenterRing.Opacity = 1 - Math.Min(1, frac * 2.4) * 0.75;
    }

    // Chamado a cada passo do deslize: decide qual perfil aparece (nome, senha, fundo) e esmaece o nome e a senha
    // no meio do caminho, sem mostrar os perfis que ficam no meio de um deslize longo.
    private void OnLoginPositionChanged()
    {
        if (ProfileStore.Profiles.Count == 0 || _loginTarget < 0) return;

        var toTarget = Math.Abs(_loginPos - _loginTarget);
        var toStart = Math.Abs(_loginPos - _loginGlideFrom);
        var shown = toTarget <= toStart ? _loginTarget : _loginGlideFrom;

        if (shown != _loginIndex || !_loginShownValid) SelectLoginProfile(shown);
        ShowLoginFields(1 - Math.Min(1, Math.Min(toTarget, toStart) * 2.5));
    }

    private void ShowLoginFields(double opacity)
    {
        LoginGreeting.Opacity = opacity;
        LoginFields.Opacity = opacity;
        LoginFields.IsHitTestVisible = opacity > 0.5;
    }

    /// <summary>Desliza o carrossel até o perfil "target".</summary>
    private void GlideLogin(int target)
    {
        var count = ProfileStore.Profiles.Count;
        if (count == 0) return;

        target = Math.Clamp(target, 0, count - 1);

        _loginGlide?.Cancel();
        _loginGlideFrom = _loginIndex;
        _loginTarget = target;

        var from = _loginPos;
        var distance = Math.Abs(target - from);
        if (distance < 0.001)
        {
            FinishLoginGlide();
            return;
        }

        var ms = (int)Math.Clamp(200 + 140 * distance, 220, 620);
        _loginGlide = Tween.Run(ms, t =>
        {
            _loginPos = Tween.Lerp(from, target, Tween.Out(t));
            LayoutLoginCarousel();
            OnLoginPositionChanged();
        }, FinishLoginGlide);
    }

    private void FinishLoginGlide()
    {
        if (_loginTarget >= 0)
        {
            _loginPos = _loginTarget;
            SelectLoginProfile(_loginTarget);
        }

        _loginTarget = -1;
        LayoutLoginCarousel();
        ShowLoginFields(1);
        FocusLoginField();
    }

    // Muda o perfil selecionado: nome, senha, fonte, fundo, contorno, animações e formato do relógio passam a ser os dele.
    private void SelectLoginProfile(int index)
    {
        _loginIndex = Math.Clamp(index, 0, Math.Max(0, ProfileStore.Profiles.Count - 1));

        var profile = LoginSelected;
        if (_loginShownValid && profile?.Id == _loginShownId) return;

        _loginShownValid = true;
        _loginShownId = profile?.Id;

        UpdateLoginInfo(profile);
        ApplyLoginLook(profile);
        BuildLoginStrip();
    }

    // Todo campo de senha tem o botão de olho (classe "revealPasswordButton" do tema). Mostrar a senha vale só
    // enquanto o campo está na tela: ao trocar de perfil ou abrir/fechar um painel, todas voltam a ficar escondidas.
    private void HidePasswords()
    {
        foreach (var box in new[]
                 {
                     LoginBox, UnlockBox,
                     LoginPwBox, LoginPwConfirm, LoginResetBox, LoginResetConfirm,
                     NewProfilePw, NewProfilePwConfirm, NewProfileReset, NewProfileResetConfirm,
                     DiaryPasswordBox, DiaryPasswordConfirm, DiaryResetBox, DiaryResetConfirm,
                 })
        {
            box.RevealPassword = false;
        }
    }

    private void UpdateLoginInfo(ProfileInfo? profile)
    {
        LoginError.IsVisible = false;
        LoginBox.Text = string.Empty;
        HidePasswords();

        if (profile is null)
        {
            LoginGreeting.Text = "Bem-vindo ao Nano Leaf";
            LoginBox.IsVisible = false;
            LoginEnter.Content = "Criar perfil";
            LoginEnter.IsVisible = true;
            LoginForgot.IsVisible = false;
            return;
        }

        LoginGreeting.Text = $"Olá, {profile.DisplayName}";
        LoginBox.IsVisible = profile.HasPassword;
        LoginEnter.Content = "Entrar";
        LoginEnter.IsVisible = true;
        LoginForgot.IsVisible = profile.HasPassword && profile.HasReset;
    }

    private void ApplyLoginLook(ProfileInfo? profile)
    {
        var settings = profile is null
            ? null
            : AppSettings.LoadFrom(Path.Combine(profile.FullDir, "settings.json"), out _);

        _loginClockSettings = settings;

        // "Desligar animações" do perfil já vale na tela de login dele.
        ApplyAnimationMode(settings?.AnimationsOff == true);

        var outline = OutlineFor(settings);
        LoginCenterRing.BorderBrush = outline.Enabled ? outline.Accent : Brush.Parse("#40FFFFFF");

        ApplyLoginFont(settings);
        ApplyLoginBackground(profile, settings);
        UpdateLoginClock();
    }

    private void FocusLoginField()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!_loginActive || Overlay.IsVisible || _loginTarget >= 0 || _dockDragIndex >= 0) return;

            if (LoginSelected is { HasPassword: true }) LoginBox.Focus();
            else LoginEnter.Focus();
        });
    }

    // A tela de login usa a fonte do perfil selecionado (a mesma de Aparência > Fonte > Texto do app).
    // O relógio pisca rapidinho na troca; o nome e a senha já estão apagados nesse momento (meio do deslize).
    private void ApplyLoginFont(AppSettings? settings)
    {
        var value = FontValueFor(settings);
        if (_loginFontApplied && string.Equals(value, _loginFontValue, StringComparison.Ordinal)) return;

        var first = !_loginFontApplied;
        _loginFontApplied = true;
        _loginFontValue = value;

        _loginFontFade?.Cancel();
        if (first)
        {
            LoginLayer.SetValue(TextElement.FontFamilyProperty, FontFamilyFor(value)); // herdado por todo o texto da tela
            LoginClock.Opacity = 1;
            return;
        }

        var start = LoginClock.Opacity;
        _loginFontFade = Tween.Run(90, t => LoginClock.Opacity = start * (1 - t), () =>
        {
            LoginLayer.SetValue(TextElement.FontFamilyProperty, FontFamilyFor(value));
            _loginFontFade = Tween.Run(180, t => LoginClock.Opacity = Tween.Out(t));
        });
    }

    // ---------- Doca de perfis: escolher (clique) e mudar a ordem (segurar e arrastar) ----------

    private sealed class DockItem
    {
        public DockItem(Border view, TranslateTransform move)
        {
            View = view;
            Move = move;
        }

        public Border View { get; }
        public TranslateTransform Move { get; }
        public double Target { get; set; }       // deslocamento para onde está indo (abrir espaço para a arrastada)
        public TweenHandle? Anim { get; set; }
    }

    private readonly List<DockItem> _dockItems = new();
    private int _dockDragIndex = -1;   // foto pressionada (-1: nenhuma)
    private int _dockDropIndex = -1;   // onde ela fica se soltar agora
    private bool _dockDragMoved;       // passou do limite: é arraste, não clique
    private double _dockDragStartX;

    private const double DockSlot = 50; // largura de uma foto da doca (44) + espaço entre elas (6)

    private void BuildLoginStrip()
    {
        foreach (var item in _dockItems) item.Anim?.Cancel();
        LoginStrip.Children.Clear();
        _dockItems.Clear();
        _dockDragIndex = -1;

        var selectedIndex = Math.Clamp(_loginIndex, 0, Math.Max(0, ProfileStore.Profiles.Count - 1));
        var several = ProfileStore.Profiles.Count > 1;

        for (var i = 0; i < ProfileStore.Profiles.Count; i++)
        {
            var profile = ProfileStore.Profiles[i];
            var index = i;
            var selected = i == selectedIndex;
            var move = new TranslateTransform();

            var ring = new Border
            {
                Padding = new Thickness(2),
                CornerRadius = new CornerRadius(24),
                BorderThickness = new Thickness(2),
                BorderBrush = selected ? Brush.Parse("#E6FFFFFF") : Brushes.Transparent,
                Background = Brushes.Transparent,
                Cursor = new Cursor(StandardCursorType.Hand),
                Opacity = selected ? 1 : 0.6,
                RenderTransform = move,
                Child = MakeAvatar(36, profile.Name, ImageCache.Get(profile.AvatarPath, ImageCache.AvatarWidth), profile.AvatarFrame),
            };
            ToolTip.SetTip(ring, several
                ? $"{profile.DisplayName} · segure e arraste para mudar a ordem"
                : profile.DisplayName);

            ring.PointerEntered += (_, _) => ring.Opacity = 1;
            ring.PointerExited += (_, _) =>
            {
                if (_dockDragIndex != index) ring.Opacity = index == _loginIndex ? 1 : 0.6;
            };
            ring.PointerPressed += (_, e) => OnDockPressed(index, ring, e);
            ring.PointerMoved += (_, e) => OnDockMoved(e);
            ring.PointerReleased += (_, e) => OnDockReleased(e);
            ring.PointerCaptureLost += (_, _) => CancelDockDrag();

            _dockItems.Add(new DockItem(ring, move));
            LoginStrip.Children.Add(ring);
        }
    }

    private void OnDockPressed(int index, Border ring, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(ring).Properties.IsLeftButtonPressed || _loginBusy || !_loginActive || Overlay.IsVisible) return;

        e.Handled = true;
        _dockDragIndex = index;
        _dockDropIndex = index;
        _dockDragMoved = false;
        _dockDragStartX = e.GetPosition(LoginStrip).X;
        e.Pointer.Capture(ring);
    }

    private void OnDockMoved(PointerEventArgs e)
    {
        if (_dockDragIndex < 0 || _dockDragIndex >= _dockItems.Count) return;

        var dx = e.GetPosition(LoginStrip).X - _dockDragStartX;
        var dragged = _dockItems[_dockDragIndex];

        if (!_dockDragMoved)
        {
            if (Math.Abs(dx) < 5 || _dockItems.Count < 2) return; // ainda é um clique
            _dockDragMoved = true;
            dragged.Anim?.Cancel();
            dragged.View.ZIndex = 10;
            dragged.View.Cursor = new Cursor(StandardCursorType.SizeWestEast);
        }

        // A foto arrastada segue o mouse sem sair da fileira.
        var n = _dockItems.Count;
        dx = Math.Clamp(dx, -_dockDragIndex * DockSlot, (n - 1 - _dockDragIndex) * DockSlot);
        dragged.Move.X = dx;
        dragged.View.Opacity = 1;

        var drop = Math.Clamp(_dockDragIndex + (int)Math.Round(dx / DockSlot), 0, n - 1);
        if (drop == _dockDropIndex) return;

        // As outras abrem espaço para onde a foto vai cair.
        _dockDropIndex = drop;
        for (var j = 0; j < n; j++)
        {
            if (j == _dockDragIndex) continue;

            double target = 0;
            if (drop > _dockDragIndex && j > _dockDragIndex && j <= drop) target = -DockSlot;
            else if (drop < _dockDragIndex && j >= drop && j < _dockDragIndex) target = DockSlot;

            AnimateDockItem(_dockItems[j], target);
        }
    }

    private static void AnimateDockItem(DockItem item, double target)
    {
        if (Math.Abs(item.Target - target) < 0.1) return;

        item.Target = target;
        item.Anim?.Cancel();

        var from = item.Move.X;
        item.Anim = Tween.Run(130, t => item.Move.X = Tween.Lerp(from, target, Tween.Out(t)));
    }

    private void OnDockReleased(PointerReleasedEventArgs e)
    {
        if (_dockDragIndex < 0) return;

        var from = _dockDragIndex;
        var to = _dockDropIndex;
        var moved = _dockDragMoved;

        _dockDragIndex = -1; // antes de soltar a captura (que avisa "captura perdida")
        e.Pointer.Capture(null);
        e.Handled = true;

        if (!moved)
        {
            GlideLogin(from); // clique simples: escolhe o perfil
            return;
        }

        if (to != from) MoveProfile(from, to);
        else BuildLoginStrip(); // voltou para o mesmo lugar
    }

    private void CancelDockDrag()
    {
        if (_dockDragIndex < 0) return;

        _dockDragIndex = -1;
        BuildLoginStrip();
    }

    // Muda a ordem dos perfis (doca, carrossel e ← →), grava e continua no mesmo perfil selecionado.
    private void MoveProfile(int from, int to)
    {
        var selectedId = LoginSelected?.Id;

        var profile = ProfileStore.Profiles[from];
        ProfileStore.Profiles.RemoveAt(from);
        ProfileStore.Profiles.Insert(to, profile);
        ProfileStore.Save();

        _loginIndex = Math.Max(0, ProfileStore.Profiles.FindIndex(p => p.Id == selectedId));

        _loginGlide?.Cancel();
        _loginTarget = -1;
        BuildLoginCarousel();
        _loginPos = _loginIndex;
        LayoutLoginCarousel();
        ShowLoginFields(1);
        BuildLoginStrip();
        FocusLoginField();
    }

    // ---------- Teclas ----------

    private void MoveLogin(int step)
    {
        var count = ProfileStore.Profiles.Count;
        if (count < 2 || _loginBusy || !_loginActive || _dockDragIndex >= 0) return;

        // Apertar de novo durante o deslize anda mais um; do último volta ao primeiro (e vice-versa).
        var from = _loginTarget >= 0 ? _loginTarget : _loginIndex;
        GlideLogin(((from + step) % count + count) % count);
    }

    // Teclas na tela de login: ← → trocam de perfil (num campo de senha com texto, movem o cursor); Enter entra.
    private void HandleLoginKey(KeyEventArgs e)
    {
        if (Overlay.IsVisible) return; // um painel aberto (novo perfil, senha) cuida das próprias teclas

        if ((e.Key == Key.Left || e.Key == Key.Right) && e.KeyModifiers == KeyModifiers.None)
        {
            if (FocusManager?.GetFocusedElement() is TextBox { Text.Length: > 0 }) return;

            e.Handled = true;
            MoveLogin(e.Key == Key.Left ? -1 : +1);
            return;
        }

        if (e.Key == Key.Enter && LoginSelected is { HasPassword: false })
        {
            // Com outro botão em foco (setas, "Novo perfil"), o Enter é dele.
            if (FocusManager?.GetFocusedElement() is Button button && !ReferenceEquals(button, LoginEnter)) return;

            e.Handled = true;
            _ = TryLoginAsync();
        }
    }

    private void ShowLoginError(string message)
    {
        LoginError.Text = message;
        LoginError.IsVisible = true;
    }

    // ---------- Relógio e fundo da tela de login ----------

    private void UpdateLoginClock()
    {
        if (!_loginActive) return;

        var now = DateTime.Now;
        var settings = _loginClockSettings;

        string time;
        if (settings?.Use12HourClock == true)
        {
            time = now.ToString("h:mm", System.Globalization.CultureInfo.InvariantCulture);
            if (settings.ShowAmPm) time += now.Hour < 12 ? " AM" : " PM";
        }
        else
        {
            time = now.ToString("HH:mm", Pt);
        }

        LoginTime.Text = time;
        LoginDate.Text = now.ToString("dddd, d 'de' MMMM", Pt);
    }

    // Fundo do perfil (Aparência > Fundo da tela de login). Troca com fade cruzado; o mesmo fundo não é recarregado.
    private void ApplyLoginBackground(ProfileInfo? profile, AppSettings? settings)
    {
        var mode = profile is null ? LoginBackgrounds.None : LoginBackgrounds.Normalize(profile.LoginBackground);
        var key = profile is null ? "none" : profile.Id + "|" + mode;
        if (key == _loginBackgroundKey) return;

        _loginBackgroundKey = key;
        var token = ++_loginToken;
        _loginSlideTimer.Stop();
        _loginImages.Clear();

        if (profile is null || mode == LoginBackgrounds.None)
        {
            ShowLoginImage(null, 500);
            return;
        }

        _ = LoadLoginImagesAsync(profile, settings, mode, token);
    }

    // Mesma técnica do fundo da tela principal: a imagem é carregada pequena e ampliada (o desfoque sai de graça).
    private async Task LoadLoginImagesAsync(ProfileInfo profile, AppSettings? settings, string mode, int token)
    {
        var dir = profile.FullDir;
        var images = Path.Combine(dir, "images");
        var background = AppPaths.ResolveImage(settings?.BackgroundImagePath, images);
        var useCardAsAppBackground = settings?.UseCardImageAsBackground == true;
        var blur = Math.Max(settings?.BackgroundBlur ?? 12, 10); // sempre desfocado, para o texto ficar legível
        var width = (int)Math.Clamp(1600 / (1 + blur * 0.5), 48, 1600);

        static bool Exists(string? path) => !string.IsNullOrEmpty(path) && File.Exists(path);

        var bitmaps = await Task.Run(() =>
        {
            var paths = new List<string>();

            switch (mode)
            {
                case LoginBackgrounds.Cards:
                    paths.AddRange(StateStore.PeekCardImages(dir).OrderBy(_ => Random.Shared.Next()).Take(8));
                    if (paths.Count == 0 && Exists(background)) paths.Add(background!);
                    break;

                case LoginBackgrounds.App:
                    var current = useCardAsAppBackground ? StateStore.PeekCurrentCardImage(dir) : null;
                    if (current is not null) paths.Add(current);
                    else if (Exists(background)) paths.Add(background!);
                    break;

                default: // cartão atual; sem imagem nele, o fundo do app; sem isso, qualquer cartão com imagem
                    var card = StateStore.PeekCurrentCardImage(dir);
                    if (card is not null) paths.Add(card);
                    else if (Exists(background)) paths.Add(background!);
                    else if (StateStore.PeekCardImages(dir).FirstOrDefault() is { } any) paths.Add(any);
                    break;
            }

            return paths.Select(p => ImageCache.Get(p, width, keepSmall: false)).OfType<Bitmap>().ToList();
        });

        if (!_loginActive || token != _loginToken) return;

        if (bitmaps.Count == 0)
        {
            ShowLoginImage(null, 500);
            return;
        }

        _loginImages.AddRange(bitmaps);
        _loginImageIndex = 0;
        ShowLoginImage(_loginImages[0], 700);
        if (_loginImages.Count > 1) _loginSlideTimer.Start();
    }

    private void ShowLoginImage(Bitmap? bitmap, int milliseconds)
    {
        _loginFade?.Complete();
        if (bitmap is null && _loginFront.Source is null) return;

        var incoming = _loginBack;
        var outgoing = _loginFront;
        incoming.Source = bitmap;
        incoming.Opacity = 0;
        (_loginFront, _loginBack) = (incoming, outgoing);

        var from = outgoing.Opacity;
        _loginFade = Tween.Run(milliseconds, t =>
        {
            var e = Tween.InOut(t);
            incoming.Opacity = bitmap is null ? 0 : e;
            outgoing.Opacity = from * (1 - e);
        }, () => outgoing.Source = null);
    }

    private void NextLoginImage()
    {
        if (!_loginActive || _loginImages.Count < 2) return;

        _loginImageIndex = (_loginImageIndex + 1) % _loginImages.Count;
        ShowLoginImage(_loginImages[_loginImageIndex], 1500);
    }

    private void StopLoginScreen()
    {
        _loginToken++;
        _loginBackgroundKey = null;
        _loginClockTimer.Stop();
        _loginSlideTimer.Stop();
        _loginFade?.Cancel();
        _loginGlide?.Cancel();
        _loginFontFade?.Cancel();
        _loginTarget = -1;
        _dockDragIndex = -1;
        _loginImages.Clear();
    }

    // ---------- Entrar ----------

    private async Task TryLoginAsync()
    {
        if (_loginBusy || !_loginActive || Overlay.IsVisible || _dockDragIndex >= 0) return;

        _loginGlide?.Complete(); // Enter no meio do deslize: termina o deslize e entra no perfil de destino
        if (LoginSelected is not { } profile) return;

        if (profile.HasPassword)
        {
            var password = LoginBox.Text ?? string.Empty;
            if (password.Length == 0)
            {
                ShowLoginError("Digite a senha.");
                LoginBox.Focus();
                return;
            }

            var salt = profile.PasswordSalt;
            var hash = profile.PasswordHash;

            _loginBusy = true;
            LoginEnter.IsEnabled = false;

            bool ok;
            try
            {
                ok = await Task.Run(() => PasswordHash.Verify(password, salt, hash)); // lento de propósito
            }
            finally
            {
                _loginBusy = false;
                LoginEnter.IsEnabled = true;
            }

            if (!_loginActive || !ReferenceEquals(profile, LoginSelected)) return; // trocou de perfil enquanto conferia

            if (!ok)
            {
                LoginBox.Text = string.Empty;
                ShowLoginError("Senha incorreta.");
                LoginBox.Focus();
                return;
            }
        }

        EnterProfile(profile);
    }

    private async Task ForgotLoginAsync()
    {
        if (_loginBusy || !_loginActive || LoginSelected is not { } profile) return;

        if (!profile.HasReset)
        {
            ShowLoginError("Este perfil não tem senha de reset, então não dá para redefinir a senha por aqui.");
            return;
        }

        _loginBusy = true;
        try
        {
            var typed = await PasswordPromptAsync(
                "Senha de reset",
                $"Digite a senha de reset de “{profile.DisplayName}” para definir uma nova senha.",
                password => PasswordHash.Verify(password, profile.ResetSalt, profile.ResetHash),
                abandon: null,
                allowForgot: false);

            if (typed.Password is null) return;

            if (await AskLoginFormAsync($"Nova senha de “{profile.DisplayName}”", profile) is { } form)
                await ApplyLoginFormAsync(profile, form);

            EnterProfile(profile); // a senha de reset provou quem é: entra (com a senha nova, ou a antiga se cancelou)
        }
        finally
        {
            _loginBusy = false;
        }
    }

    private void EnterProfile(ProfileInfo profile)
    {
        if (!_loginActive || _sessionStarted) return;

        _loginActive = false;
        StopLoginScreen();
        LoginBox.Text = string.Empty;
        LoginError.IsVisible = false;

        ProfileStore.LastProfile = profile.Id;
        ProfileStore.Save();

        StartSession(profile);
        MainView.IsVisible = true;

        Tween.Run(220, t => LoginLayer.Opacity = 1 - Tween.In(t), () =>
        {
            LoginLayer.IsVisible = false;
            LoginLayer.Opacity = 1;
            _loginFront.Source = null;
            _loginBack.Source = null;
        });
    }

    // ---------- Sair do perfil, trocar de perfil, fechar ----------

    // Ao fechar a janela (ou trocar de perfil): grava o que estiver só na memória.
    private void SaveSessionOnClose()
    {
        if (!SessionLive || _discardOnClose) return;

        SaveDiariesOnExit();
        SaveStateNow();
        _settings.Save();
    }

    // Janela fechada: para tudo que roda sozinho (relógios, salvamento automático, limpeza de imagens...), para que
    // nada desta janela continue rodando depois que outro perfil entrar.
    private void EndSession()
    {
        if (_sessionEnded) return;
        _sessionEnded = true;

        foreach (var field in typeof(MainWindow).GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
        {
            if (typeof(DispatcherTimer).IsAssignableFrom(field.FieldType))
                (field.GetValue(this) as DispatcherTimer)?.Stop();
        }

        foreach (var cleanup in _sessionCleanup)
        {
            try
            {
                cleanup();
            }
            catch (Exception)
            {
                // segue para o próximo
            }
        }

        _sessionCleanup.Clear();
        StopLoginScreen();
    }

    /// <summary>Volta para a tela de login: abre uma janela nova no mesmo lugar e fecha esta (que grava tudo ao fechar).</summary>
    private void SwitchProfile()
    {
        if (!_sessionStarted) return;

        Overlay.IsVisible = false;
        _overlayCancel = null;

        var next = new MainWindow();

        if (WindowState == WindowState.Maximized || WindowState == WindowState.FullScreen)
        {
            next.WindowStartupLocation = WindowStartupLocation.Manual;
            next.Position = Position;
            next.WindowState = WindowState;
        }
        else
        {
            next.WindowStartupLocation = WindowStartupLocation.Manual;
            next.Position = Position;
            next.Width = ClientSize.Width;
            next.Height = ClientSize.Height;
        }

        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = next;

        next.Show();
        Close();
    }

    private async Task DeleteProfileAsync()
    {
        if (_profile is not { } profile || !SessionLive) return;

        if (profile.HasPassword)
        {
            var typed = await PasswordPromptAsync(
                "Excluir perfil",
                "Digite a senha deste perfil para continuar.",
                password => PasswordHash.Verify(password, profile.PasswordSalt, profile.PasswordHash),
                abandon: null,
                allowForgot: false);

            if (typed.Password is null)
            {
                ReturnToProfilePanel();
                return;
            }
        }

        var others = ProfileStore.Profiles.Count - 1;
        var sure = await ConfirmAsync(
            "Excluir perfil",
            $"O perfil “{profile.DisplayName}” e tudo o que está nele (abas, cartões, diários, configurações e imagens) " +
            "serão apagados deste computador. Isso não pode ser desfeito." +
            (others == 0 ? " Depois, a tela de login pede para criar um perfil novo." : ""),
            "Excluir perfil");

        if (!sure)
        {
            ReturnToProfilePanel();
            return;
        }

        // Nada mais deste perfil é gravado: os arquivos são apagados assim que a janela fechar.
        _discardOnClose = true;
        EndSession();
        ProfileStore.Remove(profile);

        var victim = profile;
        SwitchProfile(); // o fechamento desta janela não grava nada (_discardOnClose)

        _ = Task.Run(async () =>
        {
            await Task.Delay(1500); // gravações em segundo plano que estavam no meio terminam antes
            ProfileStore.DeleteFiles(victim);
        });
    }

    // ---------- Menu do perfil: conta ----------

    private void RefreshProfileAccount()
    {
        if (_profile is not { } profile) return;

        ProfileSecurityText.Text = profile.HasPassword
            ? profile.HasReset ? "· com senha e senha de reset" : "· com senha (sem senha de reset)"
            : "· sem senha: qualquer pessoa neste computador entra";
        ProfileSetPassword.Content = profile.HasPassword ? "Alterar senha…" : "Definir senha…";

        // Lembra o atalho (Esc, se estiver ligado) no botão de trocar de perfil.
        var switchShortcut = _shortcuts.FirstOrDefault(s => s.Id == "switch-profile");
        ToolTip.SetTip(ProfileSwitch, switchShortcut is { Enabled: true }
            ? $"Volta para a tela de login (atalho na tela principal: {ShortcutText("switch-profile")})"
            : "Volta para a tela de login");
        ProfileDelete.Content = "Excluir perfil…";
    }

    // Volta ao menu do perfil sem perder o que foi mexido nele (foto, nome ainda não salvos).
    private void ReturnToProfilePanel()
    {
        if (!SessionLive) return;

        RefreshProfileAccount();
        ShowPanel(ProfilePanel, HideOverlay);
    }

    private async Task SetProfilePasswordAsync()
    {
        if (_profile is not { } profile) return;

        if (profile.HasPassword)
        {
            var typed = await PasswordPromptAsync(
                "Senha do perfil",
                "Digite a senha atual para continuar.",
                password => PasswordHash.Verify(password, profile.PasswordSalt, profile.PasswordHash),
                abandon: null,
                allowForgot: profile.HasReset);

            if (typed.Forgot)
            {
                var reset = await PasswordPromptAsync(
                    "Senha de reset",
                    "Digite a senha de reset para definir uma nova senha.",
                    password => PasswordHash.Verify(password, profile.ResetSalt, profile.ResetHash),
                    abandon: null,
                    allowForgot: false);

                if (reset.Password is null)
                {
                    ReturnToProfilePanel();
                    return;
                }
            }
            else if (typed.Password is null)
            {
                ReturnToProfilePanel();
                return;
            }
        }

        var heading = profile.HasPassword ? "Alterar senha do perfil" : "Definir senha do perfil";
        if (await AskLoginFormAsync(heading, profile) is { } form)
        {
            await ApplyLoginFormAsync(profile, form);
            ShowToast("Perfil", form.Password.Length > 0
                ? "Senha salva. Ela será pedida na tela de login."
                : "Senha removida: o perfil entra só com um clique.");
        }

        ReturnToProfilePanel();
    }

    // ---------- Senha e senha de reset (painel) ----------

    private async Task ApplyLoginFormAsync(ProfileInfo profile, LoginForm form)
    {
        await Task.Run(() =>
        {
            if (form.Password.Length == 0)
            {
                profile.PasswordSalt = profile.PasswordHash = null;
                profile.ResetSalt = profile.ResetHash = null;
                return;
            }

            (profile.PasswordSalt, profile.PasswordHash) = PasswordHash.Create(form.Password);

            if (form.Reset is null) return; // mantém a senha de reset atual

            if (form.Reset.Length == 0)
                profile.ResetSalt = profile.ResetHash = null;
            else
                (profile.ResetSalt, profile.ResetHash) = PasswordHash.Create(form.Reset);
        });

        ProfileStore.Save();
    }

    private Task<LoginForm?> AskLoginFormAsync(string heading, ProfileInfo profile)
    {
        LoginPanelTitle.Text = heading;
        LoginPwBox.Text = string.Empty;
        LoginPwConfirm.Text = string.Empty;
        LoginPwConfirm.IsVisible = false;
        LoginResetSection.IsVisible = false;
        LoginResetBox.Text = string.Empty;
        LoginResetConfirm.Text = string.Empty;
        LoginResetConfirm.IsVisible = false;
        LoginResetRemove.IsChecked = false;
        LoginResetRemove.IsVisible = profile.HasReset;
        LoginResetBox.Watermark = profile.HasReset
            ? "Deixe em branco para manter a atual"
            : "Para redefinir a senha se esquecê-la";
        LoginPanelError.IsVisible = false;
        LoginPanelNote.Text = "Deixe a senha em branco para o perfil ficar sem senha (bastará clicar em Entrar). A senha de reset serve para entrar de novo se você esquecer a senha.";

        ShowPanel(LoginPanel, () => CloseLoginForm(null));

        var tcs = new TaskCompletionSource<LoginForm?>();
        _loginFormTcs = tcs;

        Dispatcher.UIThread.Post(() => LoginPwBox.Focus());
        return tcs.Task;
    }

    private void ConfirmLoginForm()
    {
        var password = LoginPwBox.Text ?? string.Empty;
        var repeat = LoginPwConfirm.Text ?? string.Empty;
        var resetText = LoginResetBox.Text ?? string.Empty;
        var resetRepeat = LoginResetConfirm.Text ?? string.Empty;

        var problem = PasswordProblem(password, repeat, resetText, resetRepeat);
        if (problem is not null)
        {
            LoginPanelError.Text = problem;
            LoginPanelError.IsVisible = true;
            return;
        }

        string? reset = null; // manter a atual
        if (password.Length > 0)
            reset = LoginResetRemove.IsChecked == true ? string.Empty : resetText.Length > 0 ? resetText : null;

        CloseLoginForm(new LoginForm(password, reset));
    }

    private static string? PasswordProblem(string password, string repeat, string reset, string resetRepeat)
    {
        if (password.Length > 0 && password != repeat) return "As senhas não são iguais.";
        if (password.Length > 0 && reset.Length > 0 && reset == password) return "A senha de reset precisa ser diferente da senha.";
        if (password.Length > 0 && reset.Length > 0 && reset != resetRepeat) return "As senhas de reset não são iguais.";
        return null;
    }

    private void CloseLoginForm(LoginForm? result)
    {
        HideOverlay();

        var tcs = _loginFormTcs;
        _loginFormTcs = null;
        tcs?.TrySetResult(result);
    }

    // ---------- Novo perfil (na tela de login) ----------

    private async Task CreateProfileAsync()
    {
        if (!_loginActive || _loginBusy || Overlay.IsVisible) return;

        if (await AskNewProfileAsync() is not { } form) return;

        _loginBusy = true;
        try
        {
            var profile = await Task.Run(() =>
            {
                var created = ProfileStore.Create(form.Name);

                if (form.PhotoPath is { } photo)
                    created.AvatarPath = ImageStore.Import(photo, ImageOptimizer.AvatarSide, Path.Combine(created.FullDir, "images"));

                if (form.Password.Length > 0)
                {
                    (created.PasswordSalt, created.PasswordHash) = PasswordHash.Create(form.Password);
                    if (!string.IsNullOrEmpty(form.Reset))
                        (created.ResetSalt, created.ResetHash) = PasswordHash.Create(form.Reset);
                }

                return created;
            });

            ProfileStore.Profiles.Add(profile);
            if (!ProfileStore.Save())
                ShowToast("Perfil", "Não foi possível gravar a lista de perfis no disco. O perfil existe só até fechar o app.");

            // O perfil novo entra pela direita do carrossel e desliza até o meio.
            BuildLoginCarousel();
            UpdateLoginArrows();
            LayoutLoginCarousel();
            GlideLogin(ProfileStore.Profiles.Count - 1);
        }
        catch (Exception ex)
        {
            ShowLoginError("Não foi possível criar o perfil: " + ex.Message);
        }
        finally
        {
            _loginBusy = false;
        }
    }

    private Task<NewProfileForm?> AskNewProfileAsync()
    {
        _newProfilePhoto = null;
        _newProfileBitmap = null;
        NewProfileName.Text = string.Empty;
        NewProfilePw.Text = string.Empty;
        NewProfilePwConfirm.Text = string.Empty;
        NewProfilePwConfirm.IsVisible = false;
        NewProfileResetSection.IsVisible = false;
        NewProfileReset.Text = string.Empty;
        NewProfileResetConfirm.Text = string.Empty;
        NewProfileResetConfirm.IsVisible = false;
        NewProfileError.IsVisible = false;
        UpdateNewProfilePreview();

        ShowPanel(NewProfilePanel, () => CloseNewProfile(null));

        var tcs = new TaskCompletionSource<NewProfileForm?>();
        _newProfileTcs = tcs;

        Dispatcher.UIThread.Post(() => NewProfileName.Focus());
        return tcs.Task;
    }

    private void UpdateNewProfilePreview()
    {
        NewProfilePreview.Child = MakeAvatar(96, NewProfileName.Text, _newProfileBitmap);
        NewProfileRemovePhoto.IsEnabled = _newProfileBitmap is not null;
    }

    // Antes de alguém entrar não há pasta de imagens de perfil aberta: guarda o arquivo original e só copia ao criar.
    private async Task PickNewProfilePhotoAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Escolher foto do perfil",
            AllowMultiple = false,
            FileTypeFilter = new[] { FilePickerFileTypes.ImageAll },
        });

        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;

        var bitmap = await Task.Run(() => ImageStore.LoadScaled(path, ImageCache.AvatarWidth));
        if (bitmap is null)
        {
            NewProfileError.Text = "Não foi possível abrir essa imagem.";
            NewProfileError.IsVisible = true;
            return;
        }

        _newProfilePhoto = path;
        _newProfileBitmap = bitmap;
        UpdateNewProfilePreview();
    }

    private void ConfirmNewProfile()
    {
        var name = NewProfileName.Text?.Trim() ?? string.Empty;
        var password = NewProfilePw.Text ?? string.Empty;
        var repeat = NewProfilePwConfirm.Text ?? string.Empty;
        var reset = NewProfileReset.Text ?? string.Empty;
        var resetRepeat = NewProfileResetConfirm.Text ?? string.Empty;

        string? problem = null;
        if (name.Length == 0) problem = "Digite um nome para o perfil.";
        else if (ProfileStore.Profiles.Any(p => string.Equals(p.Name.Trim(), name, StringComparison.CurrentCultureIgnoreCase)))
            problem = "Já existe um perfil com esse nome.";
        else problem = PasswordProblem(password, repeat, reset, resetRepeat);

        if (problem is not null)
        {
            NewProfileError.Text = problem;
            NewProfileError.IsVisible = true;
            return;
        }

        CloseNewProfile(new NewProfileForm(name, password, password.Length > 0 && reset.Length > 0 ? reset : null, _newProfilePhoto));
    }

    private void CloseNewProfile(NewProfileForm? result)
    {
        Overlay.IsVisible = false;
        _overlayCancel = null;
        _newProfileBitmap = null;

        var tcs = _newProfileTcs;
        _newProfileTcs = null;
        tcs?.TrySetResult(result);

        if (result is null && _loginActive) ShowLoginProfile(); // devolve o foco à tela de login
    }
}
