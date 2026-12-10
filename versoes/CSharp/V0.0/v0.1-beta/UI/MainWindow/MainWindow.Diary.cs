using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace NanoLeaf;

// Diário: um espaço à parte (atalho Ctrl+Alt+Shift+Z) com diários privados, com ou sem senha.
// Modelo, criptografia e arquivo ficam em Diary.cs; aqui ficam a tela e o fluxo (criar, abrir, editar, excluir).
public partial class MainWindow
{
    private List<DiaryInfo>? _diaries;          // carregada na primeira vez que o Diário é aberto
    private bool _diaryActive;                  // o espaço do Diário está na tela
    private DiaryInfo? _diaryOpen;              // diário aberto agora (página de escrita)
    private TextBox _diaryBox = null!;
    private bool _diaryLoading;                 // trocando o texto do campo por código (não conta como edição)
    private bool _diaryDirty;
    private DispatcherTimer _diarySaveTimer = null!;
    private TweenHandle? _diaryTween;
    private TweenHandle? _diaryPageTween;
    private bool _diaryBusy;                    // um fluxo (senha, criar, editar, excluir) está em andamento
    private bool _diaryWriting;
    private bool _diaryWarned;
    private string? _diaryPendingJson;

    // Resultado do painel de criar/editar diário.
    private sealed class DiaryForm
    {
        public string Title = string.Empty;
        public string Password = string.Empty;
        public string? Reset;                    // null = manter a senha de reset atual; "" = remover; outro = definir
        public bool Hidden;
        public string? ImagePath;
        public ImageFrame Frame = new();
    }

    private TaskCompletionSource<DiaryForm?>? _diaryFormTcs;
    private FrameEditor _diaryFrameEditor = null!;
    private string? _diaryFormImagePath;         // imagem escolhida no painel (ainda não salva no diário)
    private Bitmap? _diaryFormBitmap;
    private ImageFrame _diaryFormFrame = new();

    // Painel de senha (serve para diários e para o login do app).
    private TaskCompletionSource<(string? Password, bool Forgot)>? _unlockTcs;
    private Func<string, bool>? _unlockVerify;
    private Action? _unlockAbandon;
    private bool _unlockBusy;

    private void InitDiary()
    {
        // O campo de escrita tem o mesmo visual do cartão de Anotação.
        _diaryBox = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Watermark = "Escreva aqui o seu dia…",
            FontSize = 16,
            Padding = new Thickness(26),
            VerticalContentAlignment = VerticalAlignment.Top,
        };
        _diaryBox.Classes.Add("plain");
        Ui.OnText(_diaryBox, OnDiaryText);

        DiaryEditorHost.Child = new Border
        {
            Child = _diaryBox,
            CornerRadius = new CornerRadius(16),
            Background = Brush.Parse("#121715"),
            BorderBrush = Brush.Parse("#232927"),
            BorderThickness = new Thickness(1),
        };

        _diarySaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _diarySaveTimer.Tick += (_, _) => FlushDiary();

        DiaryExit.Click += (_, _) => CloseDiary();
        DiaryBack.Click += (_, _) => DiaryToList();
        DiaryEdit.Click += async (_, _) =>
        {
            if (_diaryOpen is { } d) await EditDiaryAsync(d);
        };

        // Criar / editar
        _diaryFrameEditor = new FrameEditor(200, 200, false);
        DiaryFrameHost.Child = _diaryFrameEditor;

        DiaryPanelCancel.Click += (_, _) => CloseDiaryForm(null);
        DiaryPanelOk.Click += (_, _) => ConfirmDiaryForm();
        DiaryPickImage.Click += async (_, _) => await PickDiaryImageAsync();
        DiaryRemoveImage.Click += (_, _) =>
        {
            _diaryFormImagePath = null;
            _diaryFormBitmap = null;
            _diaryFormFrame = new ImageFrame();
            UpdateDiaryFormImage();
        };

        foreach (var box in new[] { DiaryTitleBox, DiaryPasswordBox, DiaryPasswordConfirm, DiaryResetBox, DiaryResetConfirm })
            Ui.Hook(box, e =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                ConfirmDiaryForm();
            });

        Ui.OnText(DiaryPasswordBox, text =>
        {
            DiaryPasswordConfirm.IsVisible = text.Length > 0; // só pede para repetir quando há senha
            if (text.Length == 0) DiaryPasswordConfirm.Text = string.Empty;
            DiaryResetSection.IsVisible = text.Length > 0;    // senha de reset só faz sentido com senha
            DiaryPanelError.IsVisible = false;
        });

        Ui.OnText(DiaryResetBox, text =>
        {
            DiaryResetConfirm.IsVisible = text.Length > 0;
            if (text.Length == 0) DiaryResetConfirm.Text = string.Empty;
            DiaryPanelError.IsVisible = false;
        });
    }

    // Painel de senha (diários e login): ligado já na abertura da janela, pois a tela de login também usa.
    private void InitPasswordPrompt()
    {
        UnlockCancel.Click += (_, _) => CloseUnlock(null, false);
        UnlockForgot.Click += (_, _) => CloseUnlock(null, true);
        UnlockOk.Click += async (_, _) => await TryUnlockPanelAsync();
        Ui.Hook(UnlockBox, e =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            _ = TryUnlockPanelAsync();
        });
    }

    // ---------- Entrar e sair do espaço do Diário ----------

    private string ShortcutText(string id)
    {
        var shortcut = _shortcuts.FirstOrDefault(s => s.Id == id);
        return shortcut is null ? string.Empty : string.Join(" + ", shortcut.Current.Labels());
    }

    private void ToggleDiary()
    {
        if (_diaryActive)
        {
            CloseDiary();
            return;
        }

        if (_restActive || _restBusy || Overlay.IsVisible || _diaryBusy) return;

        OpenDiarySpace();
    }

    private void OpenDiarySpace()
    {
        _diaries ??= DiaryStore.Load();
        _diaryActive = true;
        _diaryOpen = null;

        DiaryHint.Text = $"Clique para abrir · botão direito para editar ou excluir · {ShortcutText("open-diary")} ou Esc para sair";
        BuildDiaryTiles();

        DiaryListPage.IsVisible = true;
        DiaryListPage.Opacity = 1;
        DiaryPage.IsVisible = false;
        DiaryLayer.IsVisible = true;
        MainView.IsHitTestVisible = false;

        _diaryTween?.Cancel();
        var from = DiaryLayer.Opacity;
        _diaryTween = Tween.Run(240, t => DiaryLayer.Opacity = Tween.Lerp(from, 1, Tween.Out(t)), () =>
        {
            DiaryLayer.Opacity = 1;
            if (_diaryActive) MainView.IsVisible = false; // sem a tela principal por baixo, o app deixa de desenhá-la
        });

        Dispatcher.UIThread.Post(() => DiaryExit.Focus());
    }

    private void CloseDiary()
    {
        if (!_diaryActive) return;

        FlushDiary();
        if (_diaries is not null)
        {
            foreach (var diary in _diaries) diary.Lock(); // diários com senha somem da memória
        }

        _diaryOpen = null;
        ClearDiaryBox();
        _diaryActive = false;

        MainView.IsVisible = true;
        MainView.IsHitTestVisible = true;

        _diaryTween?.Cancel();
        var from = DiaryLayer.Opacity;
        _diaryTween = Tween.Run(200, t => DiaryLayer.Opacity = from * (1 - Tween.In(t)), () =>
        {
            DiaryLayer.Opacity = 0;
            DiaryLayer.IsVisible = false;
        });
    }

    // Esc: dentro de um diário volta para a lista; na lista, sai do Diário.
    private void DiaryEscape()
    {
        if (_diaryOpen is not null) DiaryToList();
        else CloseDiary();
    }

    // Grava na saída do app (o salvamento do diário normalmente é feito alguns instantes depois de digitar).
    private void SaveDiariesOnExit()
    {
        if (_diaries is null) return;

        FlushDiary();
        foreach (var diary in _diaries)
        {
            if (diary.Protected && diary.Unlocked) diary.Seal();
        }

        DiaryStore.Write(DiaryStore.Capture(_diaries), DataFile("diaries.json"));
    }

    // ---------- Lista de diários ----------

    private void BuildDiaryTiles()
    {
        DiaryTiles.Children.Clear();

        var add = new Button
        {
            Content = Ui.Plus(46, 3, "#55605B"),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 24, 24),
        };
        add.Classes.Add("diarytile");
        ToolTip.SetTip(add, "Novo diário");
        add.Click += async (_, _) => await NewDiaryAsync();
        DiaryTiles.Children.Add(add);

        foreach (var diary in _diaries ?? new List<DiaryInfo>())
            DiaryTiles.Children.Add(MakeDiaryTile(diary));
    }

    // Como o diário é chamado nas mensagens: um diário oculto não mostra o título em lugar nenhum da lista.
    private static string DiaryName(DiaryInfo diary) => diary.Hidden ? "este diário" : $"“{diary.Title}”";

    private const double DiaryTileRadius = 36; // mesmo valor do estilo Button.diarytile (App.axaml)

    private Button MakeDiaryTile(DiaryInfo diary)
    {
        var root = new Grid();

        if (diary.Hidden)
        {
            // Oculto: nada do ícone nem do título aparece.
            var hidden = new StackPanel
            {
                Spacing = 10,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            hidden.Children.Add(new Border { Child = Ui.EyeOffIcon(30, "#55605B"), HorizontalAlignment = HorizontalAlignment.Center });
            hidden.Children.Add(new TextBlock
            {
                Text = "Diário oculto",
                FontSize = 12,
                Foreground = Brush.Parse("#55605B"),
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            root.Children.Add(hidden);
        }
        else
        {
            var bitmap = string.IsNullOrEmpty(diary.ImagePath) ? null : ImageCache.Get(diary.ImagePath, 512);
            if (bitmap is not null)
            {
                root.Children.Add(new Border { Background = ImageFraming.Brush(bitmap, diary.Frame, 1.0) });
                root.Children.Add(new Border // sombra embaixo, para o título continuar legível sobre a imagem
                {
                    Background = new LinearGradientBrush
                    {
                        StartPoint = new RelativePoint(0, 0.35, RelativeUnit.Relative),
                        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                        GradientStops =
                        {
                            new GradientStop(Color.Parse("#00000000"), 0),
                            new GradientStop(Color.Parse("#CC0B100F"), 1),
                        },
                    },
                });
            }

            var content = new Grid { Margin = new Thickness(20), RowDefinitions = new RowDefinitions("Auto,*,Auto") };

            if (diary.Protected)
            {
                var mark = Ui.LockIcon(18);
                mark.HorizontalAlignment = HorizontalAlignment.Right;
                content.Children.Add(mark);
            }

            var texts = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Bottom };
            texts.Children.Add(new TextBlock
            {
                Text = diary.Title,
                FontSize = 17,
                FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                MaxLines = 2,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            texts.Children.Add(new TextBlock
            {
                Text = "Atualizado em " + diary.Updated.ToString("dd/MM/yyyy"),
                FontSize = 11,
                Foreground = Brush.Parse("#9AA29E"),
            });
            Grid.SetRow(texts, 2);
            content.Children.Add(texts);
            root.Children.Add(content);
        }

        // O botão só recorta em retângulo: a imagem (e a sombra) precisam de uma moldura com os mesmos cantos
        // arredondados do quadrado, senão ficam com as pontas quadradas por cima da borda.
        var clip = new Border
        {
            CornerRadius = new CornerRadius(DiaryTileRadius - 1), // 1 px de borda do botão
            ClipToBounds = true,
            Child = root,
        };

        var tile = new Button
        {
            Content = clip,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 24, 24),
        };
        tile.Classes.Add("diarytile");
        tile.Click += async (_, _) => await OpenDiaryAsync(diary);

        var open = new MenuItem { Header = "Abrir" };
        open.Click += async (_, _) => await OpenDiaryAsync(diary);

        var edit = new MenuItem { Header = "Editar" };
        edit.Click += async (_, _) => await EditDiaryAsync(diary);

        var delete = new MenuItem { Header = "Excluir", Foreground = Brush.Parse("#E5736B") };
        delete.Click += async (_, _) => await DeleteDiaryAsync(diary);

        var menu = new ContextMenu();
        menu.Items.Add(open);
        menu.Items.Add(edit);
        menu.Items.Add(delete);
        tile.ContextMenu = menu;

        return tile;
    }

    // ---------- Abrir, criar, editar e excluir ----------

    private async Task OpenDiaryAsync(DiaryInfo diary)
    {
        if (_diaryBusy || !_diaryActive) return;

        _diaryBusy = true;
        try
        {
            if (diary.Protected && await UnlockAsync(diary, "abrir") is null) return;

            ShowDiary(diary);
        }
        finally
        {
            _diaryBusy = false;
        }
    }

    private async Task NewDiaryAsync()
    {
        if (_diaryBusy || !_diaryActive || _diaries is null) return;

        _diaryBusy = true;
        try
        {
            if (await AskDiaryAsync("Novo diário", null, string.Empty) is not { } form) return;

            var diary = new DiaryInfo(form.Title);
            await ApplyDiaryFormAsync(diary, form); // com senha, calcular as chaves leva uma fração de segundo

            _diaries.Add(diary);
            SaveDiaries();
            BuildDiaryTiles();
            ShowDiary(diary); // já abre para escrever
        }
        finally
        {
            _diaryBusy = false;
        }
    }

    private async Task EditDiaryAsync(DiaryInfo diary)
    {
        if (_diaryBusy || !_diaryActive) return;

        _diaryBusy = true;
        try
        {
            FlushDiary(); // o que foi digitado até agora entra antes de mexer na senha

            // Mesmo com o diário já aberto, a senha é pedida de novo para entrar na edição.
            var password = string.Empty;
            if (diary.Protected)
            {
                if (await UnlockAsync(diary, "editar") is not { } typed) return;
                password = typed;
            }

            if (await AskDiaryAsync("Editar diário", diary, password) is not { } form)
            {
                RelockIfIdle(diary);
                return;
            }

            await ApplyDiaryFormAsync(diary, form);
            FinishDiaryChange(diary);
        }
        finally
        {
            _diaryBusy = false;
        }
    }

    // "Esqueci a senha": a senha de reset abre o diário e leva direto para definir uma senha nova.
    private async Task ForgotDiaryPasswordAsync(DiaryInfo diary)
    {
        var typed = await PasswordPromptAsync(
            "Senha de reset",
            $"Digite a senha de reset de {DiaryName(diary)} para definir uma nova senha.",
            diary.TryUnlockWithReset,
            () => RelockIfIdle(diary),
            allowForgot: false);

        if (typed.Password is null) return;

        if (await AskDiaryAsync("Redefinir senha", diary, string.Empty, resetMode: true) is not { } form)
        {
            RelockIfIdle(diary);
            return;
        }

        await ApplyDiaryFormAsync(diary, form);
        FinishDiaryChange(diary);
        ShowToast("Diário", "Senha redefinida.");
    }

    private async Task ApplyDiaryFormAsync(DiaryInfo diary, DiaryForm form)
    {
        diary.Title = form.Title;
        diary.Hidden = form.Hidden;
        diary.ImagePath = form.ImagePath;
        diary.Frame = form.Frame;
        diary.Updated = DateTime.Now;

        await Task.Run(() => diary.SetPassword(form.Password, form.Reset)); // vazio = sem senha
    }

    private void FinishDiaryChange(DiaryInfo diary)
    {
        SaveDiaries();

        if (ReferenceEquals(diary, _diaryOpen))
        {
            DiaryPageTitle.Text = diary.Title;
            UpdateDiaryLockMark();
            UpdateDiaryPageIcon(diary);
        }
        else
        {
            RelockIfIdle(diary);
        }

        BuildDiaryTiles();
        RequestImageCleanup(); // a imagem trocada ou removida pode ser apagada da pasta
    }

    private async Task DeleteDiaryAsync(DiaryInfo diary)
    {
        if (_diaryBusy || !_diaryActive || _diaries is null) return;

        _diaryBusy = true;
        try
        {
            if (diary.Protected && await UnlockAsync(diary, "excluir") is null) return;

            var sure = await ConfirmAsync(
                "Excluir diário",
                $"{(diary.Hidden ? "Este diário" : DiaryName(diary))} e tudo o que está escrito nele serão apagados. Isso não pode ser desfeito.");

            if (!sure)
            {
                RelockIfIdle(diary);
                return;
            }

            if (ReferenceEquals(diary, _diaryOpen)) DiaryToList();
            _diaries.Remove(diary);
            SaveDiaries();
            BuildDiaryTiles();
            RequestImageCleanup();
        }
        finally
        {
            _diaryBusy = false;
        }
    }

    // Diário destravado só para uma operação (editar, excluir) volta a ficar trancado quando ela termina.
    private void RelockIfIdle(DiaryInfo diary)
    {
        if (!ReferenceEquals(diary, _diaryOpen)) diary.Lock();
    }

    // ---------- Página de escrita ----------

    private void ShowDiary(DiaryInfo diary)
    {
        _diaryOpen = diary;
        _diaryLoading = true;
        _diaryBox.Text = diary.Text;
        _diaryLoading = false;
        _diaryDirty = false;

        DiaryPageTitle.Text = diary.Title;
        DiaryStatus.Text = string.Empty;
        UpdateDiaryLockMark();
        UpdateDiaryPageIcon(diary);

        SwapDiaryPage(showList: false);

        Dispatcher.UIThread.Post(() =>
        {
            _diaryBox.Focus();
            _diaryBox.CaretIndex = _diaryBox.Text?.Length ?? 0;
        });
    }

    private void DiaryToList()
    {
        if (_diaryOpen is null) return;

        FlushDiary();
        _diaryOpen.Lock();
        _diaryOpen = null;
        ClearDiaryBox();

        BuildDiaryTiles(); // a data de atualização pode ter mudado
        SwapDiaryPage(showList: true);
    }

    private void ClearDiaryBox()
    {
        _diaryLoading = true;
        _diaryBox.Text = string.Empty;
        _diaryLoading = false;
        _diaryDirty = false;
    }

    private void UpdateDiaryPageIcon(DiaryInfo diary)
    {
        var bitmap = string.IsNullOrEmpty(diary.ImagePath) ? null : ImageCache.Get(diary.ImagePath, 256);

        DiaryPageIcon.IsVisible = bitmap is not null;
        DiaryPageIcon.Background = bitmap is null ? null : ImageFraming.Brush(bitmap, diary.Frame, 1.0);
    }

    private void UpdateDiaryLockMark()
    {
        var protectedDiary = _diaryOpen?.Protected == true;
        DiaryLockMark.Child = protectedDiary ? Ui.LockIcon(18) : null;
        DiaryLockMark.IsVisible = protectedDiary;
    }

    // Troca entre a lista e a página de escrita com um fade rápido.
    private void SwapDiaryPage(bool showList)
    {
        var target = showList ? DiaryListPage : DiaryPage;
        var other = showList ? DiaryPage : DiaryListPage;

        other.IsVisible = false;
        target.Opacity = 0;
        target.IsVisible = true;

        _diaryPageTween?.Cancel();
        _diaryPageTween = Tween.Run(200, t => target.Opacity = Tween.Out(t), () => target.Opacity = 1);
    }

    private void OnDiaryText(string text)
    {
        if (_diaryLoading || _diaryOpen is not { } diary) return;

        diary.Text = text;
        diary.Updated = DateTime.Now;
        _diaryDirty = true;
        DiaryStatus.Text = "Salvando…";

        _diarySaveTimer.Stop();
        _diarySaveTimer.Start();
    }

    // Grava o que foi digitado (com senha, cifrado na hora da gravação).
    private void FlushDiary()
    {
        _diarySaveTimer.Stop();
        if (!_diaryDirty || _diaryOpen is null) return;

        _diaryDirty = false;
        SaveDiaries();
        DiaryStatus.Text = "Salvo";
    }

    private void SaveDiaries()
    {
        if (_diaries is null) return;

        foreach (var diary in _diaries)
        {
            if (diary.Protected && diary.Unlocked) diary.Seal(); // atualiza a versão cifrada com o texto de agora
        }

        _diaryPendingJson = DiaryStore.Capture(_diaries);
        if (!_diaryWriting) _ = DiaryWriteLoopAsync();
    }

    // Uma gravação por vez, sempre a mais recente (várias pedidas em seguida viram uma só).
    private async Task DiaryWriteLoopAsync()
    {
        _diaryWriting = true;
        try
        {
            var file = DataFile("diaries.json"); // preso ao perfil desta sessão
            while (_diaryPendingJson is { } json)
            {
                _diaryPendingJson = null;

                if (!await Task.Run(() => DiaryStore.Write(json, file)) && !_diaryWarned)
                {
                    _diaryWarned = true;
                    ShowToast("Diário", "Não foi possível gravar os diários no disco. Eles continuam abertos aqui, mas o que foi escrito pode se perder.");
                }
            }
        }
        finally
        {
            _diaryWriting = false;
        }
    }

    // ---------- Painel de criar / editar ----------

    private Task<DiaryForm?> AskDiaryAsync(string heading, DiaryInfo? existing, string password, bool resetMode = false)
    {
        DiaryPanelTitle.Text = heading;
        DiaryTitleBox.Text = existing?.Title ?? string.Empty;
        DiaryHiddenToggle.IsChecked = existing?.Hidden ?? false;

        DiaryPasswordBox.Text = password;
        DiaryPasswordConfirm.Text = password;
        DiaryPasswordConfirm.IsVisible = password.Length > 0;
        DiaryResetSection.IsVisible = password.Length > 0;
        DiaryResetBox.Text = string.Empty;
        DiaryResetConfirm.Text = string.Empty;
        DiaryResetConfirm.IsVisible = false;
        DiaryResetRemove.IsChecked = false;
        DiaryResetRemove.IsVisible = existing?.HasReset == true;
        DiaryResetBox.Watermark = existing?.HasReset == true
            ? "Deixe em branco para manter a atual"
            : "Para redefinir a senha se esquecê-la";

        _diaryFormImagePath = existing?.ImagePath;
        _diaryFormFrame = (existing?.Frame ?? new ImageFrame()).Clone();
        _diaryFormBitmap = string.IsNullOrEmpty(_diaryFormImagePath) ? null : ImageCache.Get(_diaryFormImagePath, 512);
        UpdateDiaryFormImage();

        DiaryPanelOk.Content = existing is null ? "Criar" : "Salvar";
        DiaryPanelError.IsVisible = false;
        DiaryPanelNote.Text = resetMode
            ? "Digite a nova senha. Deixe em branco para o diário ficar sem senha. A senha de reset atual continua valendo, a não ser que você troque ou remova."
            : existing is null
                ? "Deixe a senha em branco para criar um diário sem senha. Com senha, o conteúdo é gravado criptografado e não há como recuperá-lo se você esquecer a senha — a não ser pela senha de reset, se você definir uma. O título e a imagem não são criptografados."
                : "Deixe a senha em branco para remover a senha deste diário. Trocar ou remover a senha só vale depois de salvar. O título e a imagem não são criptografados.";

        ShowPanel(DiaryPanel, () => CloseDiaryForm(null));

        var tcs = new TaskCompletionSource<DiaryForm?>();
        _diaryFormTcs = tcs;

        Dispatcher.UIThread.Post(() =>
        {
            DiaryTitleBox.Focus();
            DiaryTitleBox.SelectAll();
        });
        return tcs.Task;
    }

    private void UpdateDiaryFormImage()
    {
        DiaryImagePlaceholder.IsVisible = _diaryFormBitmap is null;
        DiaryRemoveImage.IsEnabled = _diaryFormImagePath is not null;
        _diaryFrameEditor.Show(_diaryFormBitmap, _diaryFormFrame); // sem imagem, o editor some sozinho
    }

    private async Task PickDiaryImageAsync()
    {
        var picked = await PickImageAsync("Escolher imagem do diário", 512, ImageOptimizer.AvatarSide);
        if (picked is not { } image) return;

        _diaryFormImagePath = image.Path;
        _diaryFormBitmap = image.Bitmap;
        _diaryFormFrame = new ImageFrame();
        UpdateDiaryFormImage();
    }

    private void ConfirmDiaryForm()
    {
        var title = DiaryTitleBox.Text?.Trim() ?? string.Empty;
        var password = DiaryPasswordBox.Text ?? string.Empty;
        var repeat = DiaryPasswordConfirm.Text ?? string.Empty;
        var resetText = DiaryResetBox.Text ?? string.Empty;
        var resetRepeat = DiaryResetConfirm.Text ?? string.Empty;

        string? problem = null;
        if (title.Length == 0) problem = "Dê um nome ao diário.";
        else if (password.Length > 0 && password != repeat) problem = "As senhas não são iguais.";
        else if (password.Length > 0 && resetText.Length > 0 && resetText == password) problem = "A senha de reset precisa ser diferente da senha.";
        else if (password.Length > 0 && resetText.Length > 0 && resetText != resetRepeat) problem = "As senhas de reset não são iguais.";

        if (problem is not null)
        {
            DiaryPanelError.Text = problem;
            DiaryPanelError.IsVisible = true;
            return;
        }

        // Sem senha não há senha de reset. Com senha: caixa marcada remove, texto novo define, em branco mantém.
        string? reset = null;
        if (password.Length > 0)
            reset = DiaryResetRemove.IsChecked == true ? string.Empty : resetText.Length > 0 ? resetText : null;

        CloseDiaryForm(new DiaryForm
        {
            Title = title,
            Password = password,
            Reset = reset,
            Hidden = DiaryHiddenToggle.IsChecked == true,
            ImagePath = _diaryFormImagePath,
            Frame = _diaryFormFrame.Clone().Sanitized(),
        });
    }

    private void CloseDiaryForm(DiaryForm? result)
    {
        HideOverlay();

        var tcs = _diaryFormTcs;
        _diaryFormTcs = null;
        _diaryFormBitmap = null;
        tcs?.TrySetResult(result);
    }

    // ---------- Painel de senha ----------

    /// <summary>Pede a senha do diário. Devolve a senha (já conferida e com o diário destravado) ou null se cancelou.</summary>
    private async Task<string?> UnlockAsync(DiaryInfo diary, string verb)
    {
        var typed = await PasswordPromptAsync(
            "Diário protegido",
            $"Digite a senha de {DiaryName(diary)} para {verb}.",
            diary.TryUnlock,
            () => RelockIfIdle(diary),
            allowForgot: diary.HasReset);

        if (typed.Forgot)
        {
            await ForgotDiaryPasswordAsync(diary);
            return null; // a ação original (abrir, editar, excluir) é cancelada: a senha acabou de mudar
        }

        if (typed.Password is not null && diary.Migrated)
        {
            diary.Migrated = false; // diário do formato antigo foi convertido: grava no formato novo
            SaveDiaries();
        }

        return typed.Password;
    }

    /// <summary>
    /// Painel de senha genérico. "verify" confere a senha (roda fora da thread da interface); "abandon" é chamado se
    /// a senha foi aceita mas o painel já tinha sido fechado. Devolve a senha, ou Forgot = true se clicou em "Esqueci
    /// a senha", ou Password = null se cancelou.
    /// </summary>
    private Task<(string? Password, bool Forgot)> PasswordPromptAsync(
        string title, string message, Func<string, bool> verify, Action? abandon, bool allowForgot)
    {
        UnlockTitle.Text = title;
        UnlockMessage.Text = message;
        UnlockBox.Text = string.Empty;
        UnlockError.IsVisible = false;
        UnlockOk.IsEnabled = true;
        UnlockForgot.IsVisible = allowForgot;
        _unlockBusy = false;
        _unlockVerify = verify;
        _unlockAbandon = abandon;

        var tcs = new TaskCompletionSource<(string? Password, bool Forgot)>();
        _unlockTcs = tcs;

        ShowPanel(DiaryUnlockPanel, () => CloseUnlock(null, false));
        Dispatcher.UIThread.Post(() => UnlockBox.Focus());
        return tcs.Task;
    }

    private void CloseUnlock(string? password, bool forgot)
    {
        HideOverlay();

        var tcs = _unlockTcs;
        var abandon = _unlockAbandon;
        _unlockTcs = null;
        _unlockVerify = null;
        _unlockAbandon = null;

        if (password is null && !forgot) abandon?.Invoke();
        tcs?.TrySetResult((password, forgot));
    }

    private async Task TryUnlockPanelAsync()
    {
        if (_unlockBusy || _unlockVerify is not { } verify) return;

        var password = UnlockBox.Text ?? string.Empty;
        if (password.Length == 0)
        {
            UnlockError.Text = "Digite a senha.";
            UnlockError.IsVisible = true;
            return;
        }

        var tcs = _unlockTcs;
        var abandon = _unlockAbandon;
        _unlockBusy = true;
        UnlockOk.IsEnabled = false;
        UnlockError.IsVisible = false;

        bool ok;
        try
        {
            ok = await Task.Run(() => verify(password)); // a conta da chave é lenta de propósito
        }
        finally
        {
            _unlockBusy = false;
            UnlockOk.IsEnabled = true;
        }

        if (!ReferenceEquals(tcs, _unlockTcs))
        {
            // O painel foi fechado enquanto a senha era conferida: se destravou, tranca de novo.
            if (ok) abandon?.Invoke();
            return;
        }

        if (ok)
        {
            CloseUnlock(password, false);
            return;
        }

        UnlockError.Text = "Senha incorreta.";
        UnlockError.IsVisible = true;
        UnlockBox.Text = string.Empty;
        UnlockBox.Focus();
    }
}
