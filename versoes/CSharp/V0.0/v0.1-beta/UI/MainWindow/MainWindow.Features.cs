using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace NanoLeaf;

// Cor do cartão, modo de repouso (clique no relógio) e histórico de "voltar / avançar uma etapa".
public partial class MainWindow
{
    // ---------- Cor do cartão ----------

    // Pares (início, fim) do degradê. Os seis primeiros são os mesmos usados nos cartões novos.
    private static readonly (string From, string To)[] CardColors =
    {
        ("#0B3D2E", "#10261F"), ("#1E2A4A", "#0F1424"), ("#4A2A1E", "#241410"),
        ("#3A3A1A", "#1C1C0E"), ("#3A1E4A", "#1A0F24"), ("#1E4A4A", "#0F2424"),
        ("#4A1E2E", "#240F17"), ("#2B3340", "#14181F"), ("#4A3A1E", "#241C0F"),
        ("#2E4A1E", "#16240F"), ("#5A4636", "#2A2018"), ("#3A3F44", "#1A1D20"),
    };

    private void BuildEditColors()
    {
        EditColors.Children.Clear();

        foreach (var (from, to) in CardColors)
        {
            var chosen = string.Equals(from, _editFrom, StringComparison.OrdinalIgnoreCase)
                         && string.Equals(to, _editTo, StringComparison.OrdinalIgnoreCase);

            var swatch = new Border
            {
                Width = 30,
                Height = 30,
                CornerRadius = new CornerRadius(15),
                Margin = new Thickness(0, 0, 8, 8),
                BorderThickness = new Thickness(2),
                BorderBrush = Brush.Parse(chosen ? "#E8B993" : "#2A302D"),
                Cursor = new Cursor(StandardCursorType.Hand),
                Background = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                    GradientStops =
                    {
                        new GradientStop(SafeColor(from, from), 0),
                        new GradientStop(SafeColor(to, to), 1),
                    },
                },
            };

            ToolTip.SetTip(swatch, from);

            var pickedFrom = from;
            var pickedTo = to;
            swatch.PointerPressed += (_, _) =>
            {
                _editFrom = pickedFrom;
                _editTo = pickedTo;
                BuildEditColors();
                UpdateEditPreview();
            };

            EditColors.Children.Add(swatch);
        }

        // O campo mostra a cor atual (a não ser que o usuário esteja digitando nele).
        if (!EditColorBox.IsFocused && !string.Equals(EditColorBox.Text, _editFrom, StringComparison.OrdinalIgnoreCase))
        {
            _colorBoxBusy = true;
            EditColorBox.Text = _editFrom;
            _colorBoxBusy = false;
        }
    }

    // O usuário digitou uma cor (#RRGGBB): ela vira o início do degradê e o fim é a mesma cor, mais escura.
    private void OnEditColorTyped(string text)
    {
        if (_colorBoxBusy) return;

        var value = text.Trim();
        if (value.Length == 6 && !value.StartsWith('#')) value = "#" + value;
        if (value.Length != 7 || !Color.TryParse(value, out var color)) return;

        _editFrom = Hex(color);
        _editTo = Hex(Color.FromRgb((byte)(color.R * 0.45), (byte)(color.G * 0.45), (byte)(color.B * 0.45)));
        BuildEditColors();
        UpdateEditPreview();
    }

    private static string Hex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    // ---------- Pesquisa de tipo de cartão (lupa na criação de cartão) ----------

    // Tira acentos e maiúsculas, para "anotacao" achar "Anotação".
    private static string Fold(string text)
    {
        string decomposed;
        try
        {
            decomposed = text.Normalize(System.Text.NormalizationForm.FormD);
        }
        catch (ArgumentException)
        {
            decomposed = text; // texto com caractere inválido (meio emoji, por exemplo): compara como está
        }

        var builder = new System.Text.StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
                builder.Append(c);
        }

        return builder.ToString().ToLowerInvariant();
    }

    private void InitTypeSearch()
    {
        TypeSearchButton.Content = Ui.Magnifier(16, 1.8);

        TypeSearchButton.Click += (_, _) =>
        {
            if (TypeSearchBox.IsVisible)
            {
                ResetTypeSearch();
                return;
            }

            TypeSearchBox.IsVisible = true;
            Dispatcher.UIThread.Post(() => TypeSearchBox.Focus());
        };

        Ui.OnText(TypeSearchBox, _ => FilterTypes());

        Ui.Hook(TypeSearchBox, e =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true; // fecha só a busca, não o painel
                ResetTypeSearch();
                PromptBox.Focus();
            }
            else if (e.Key == Key.Enter)
            {
                e.Handled = true;
                PromptBox.Focus(); // a escolha já foi feita ao digitar: segue para o título
            }
        });
    }

    private void FilterTypes()
    {
        var query = Fold(TypeSearchBox.Text?.Trim() ?? string.Empty);
        var any = false;
        CardType? first = null;

        foreach (var (type, tile) in _typeTiles)
        {
            var match = query.Length == 0
                        || Fold(TypeName(type) + " " + TypeHint(type) + " " + TypeKeywords(type)).Contains(query);
            tile.IsVisible = match;
            if (!match) continue;

            any = true;
            first ??= type;
        }

        TypeEmptyText.IsVisible = !any;

        // O tipo escolhido sumiu da lista: escolhe o primeiro que ficou.
        if (first is { } f && !_typeTiles[_pickedType].IsVisible)
            SelectType(f);
    }

    private void ResetTypeSearch()
    {
        TypeSearchBox.Text = string.Empty;
        TypeSearchBox.IsVisible = false;
        FilterTypes();
    }

    // ---------- Modo de repouso ----------

    private bool _restActive;
    private int _restToken;                  // identifica cada entrada no repouso (carregamento atrasado de imagens é descartado)
    private TweenHandle? _restTween;
    private double _restScale = 0.25;        // o relógio do repouso nasce do tamanho e no lugar do relógio da tela principal...
    private double _restDx;                  // ...e viaja daqui (deslocamento em relação ao centro da janela) até o centro
    private double _restDy;
    private bool _restBusy;                  // a saída está animando

    // Fundo do repouso: uma imagem de cartão por vez, desfocada, trocando com uma transição suave.
    private readonly List<Bitmap> _restImages = new();
    private int _restImageIndex;
    private Image _restFront = null!;        // imagem visível agora
    private Image _restBack = null!;         // a próxima entra por aqui
    private TweenHandle? _restFade;
    private DispatcherTimer? _restSlideTimer;

    private void InitRest()
    {
        _restFront = RestImageA;
        _restBack = RestImageB;

        _restSlideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
        _restSlideTimer.Tick += (_, _) => NextRestImage();

        ClockHost.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(ClockHost).Properties.IsLeftButtonPressed) EnterRest();
        };

        // Clicar em qualquer lugar fora do relógio sai do repouso. (Dentro dele, o clique serve para selecionar o texto.)
        RestLayer.PointerPressed += (_, e) =>
        {
            if (!_restActive) return;

            if (e.Source is Visual source && (ReferenceEquals(source, RestClock) || RestClock.IsVisualAncestorOf(source)))
                return;

            ExitRest();
        };
    }

    // Calcula de onde o relógio do repouso "nasce": no lugar e no tamanho do relógio da tela principal (lá em cima).
    private void PrepareRestTransform()
    {
        // Mede com o relógio do repouso parado no centro, sem deslocamento nem escala.
        RestClock.Margin = new Thickness(0);
        RestClock.RenderTransform = null;
        RestLayer.UpdateLayout();

        var main = ClockText.TranslatePoint(new Point(ClockText.Bounds.Width / 2, ClockText.Bounds.Height / 2), Root)
                   ?? new Point(Root.Bounds.Width / 2, 70);
        var center = RestClock.TranslatePoint(new Point(RestClock.Bounds.Width / 2, RestClock.Bounds.Height / 2), Root)
                     ?? new Point(Root.Bounds.Width / 2, Root.Bounds.Height / 2);
        var time = RestTime.TranslatePoint(new Point(RestTime.Bounds.Width / 2, RestTime.Bounds.Height / 2), Root) ?? center;

        _restScale = Math.Clamp(ClockText.FontSize / RestTime.FontSize, 0.1, 1);

        // O centro da hora, depois de reduzida em torno do centro do bloco, precisa cair em cima do relógio da
        // tela principal: o deslocamento corrige a diferença.
        _restDx = main.X - center.X - _restScale * (time.X - center.X);
        _restDy = main.Y - center.Y - _restScale * (time.Y - center.Y);

        if (!double.IsFinite(_restDx) || !double.IsFinite(_restDy))
        {
            _restDx = 0;
            _restDy = -Math.Max(100, Root.Bounds.Height * 0.4);
        }
    }

    // k = 0: relógio no lugar da tela principal (em cima, pequeno); k = 1: repouso (no centro, grande).
    private void ApplyRest(double k)
    {
        var e = Tween.InOut(Math.Clamp(k, 0, 1));

        var scale = Tween.Lerp(_restScale, 1, e);
        var x = Tween.Lerp(_restDx, 0, e);
        var y = Tween.Lerp(_restDy, 0, e);

        // O relógio está centralizado: uma margem de 2×d desloca o centro dele em d.
        // (Usa margem + escala trocada a cada quadro, que atualizam a tela com certeza.)
        RestClock.RenderTransform = new ScaleTransform(scale, scale);
        RestClock.Margin = new Thickness(2 * x, 2 * y, 0, 0);

        RestScrim.Opacity = e;
        MainView.Opacity = 1 - Math.Clamp(k / 0.4, 0, 1);

        var details = Math.Clamp((k - 0.45) / 0.55, 0, 1);
        RestDetails.Opacity = details;
        RestHint.Opacity = details;
    }

    private void EnterRest()
    {
        if (_restActive || _restBusy || _interiorOpen || Overlay.IsVisible) return;

        _restActive = true;
        var token = ++_restToken;

        UpdateClock();
        RestLayer.Opacity = 1;
        RestLayer.IsVisible = true;
        RestBackdrop.Opacity = 1;
        PrepareRestTransform();
        ApplyRest(0);
        SaveResources(true);

        _restTween?.Cancel();
        _restTween = Tween.Run(750, ApplyRest, () =>
        {
            ApplyRest(1);
            MainView.IsHitTestVisible = false;
            MainView.IsVisible = false; // sem a tela principal, o app não desenha nem organiza mais nada dela
        });

        _ = LoadRestImagesAsync(token);
        Dispatcher.UIThread.Post(() => Focus()); // o foco sai dos botões da tela principal
    }

    private void ExitRest()
    {
        if (!_restActive) return;

        _restActive = false;
        _restBusy = true;
        _restToken++;
        _restSlideTimer?.Stop();
        MainView.IsVisible = true;
        MainView.IsHitTestVisible = true;
        SaveResources(false);

        _restTween?.Cancel();
        PrepareRestTransform();

        var start = RestScrim.Opacity; // se a entrada ainda estava animando, a saída parte de onde ela estava
        _restTween = Tween.Run(600, t => ApplyRest(start * (1 - t)), () =>
        {
            ApplyRest(0);
            _restFade?.Cancel();
            _restImages.Clear();
            _restFront.Source = null;
            _restBack.Source = null;
            RestBackdrop.Opacity = 0;
            RestLayer.IsVisible = false;
            MainView.Opacity = 1;
            _restBusy = false;
        });
    }

    // Imagens dos cartões, uma de cada vez, bem desfocadas. O desfoque é só carregá-las bem pequenas e ampliá-las
    // (a mesma técnica do fundo do app), então não pesa. A primeira aparece assim que carrega; as outras vêm depois.
    private async Task LoadRestImagesAsync(int token)
    {
        _restImages.Clear();
        _restSlideTimer?.Stop();
        _restFade?.Cancel();
        _restFront.Source = null;
        _restBack.Source = null;
        _restFront.Opacity = 0;
        _restBack.Opacity = 0;

        var paths = _tabs
            .SelectMany(t => t.Cards)
            .Select(c => c.ImagePath)
            .Where(p => !string.IsNullOrEmpty(p))
            .Select(p => p!)
            .Distinct()
            .OrderBy(_ => Random.Shared.Next())
            .Take(8)
            .ToList();

        if (paths.Count == 0) return;

        var width = Math.Max(128, (int)(Math.Max(Root.Bounds.Width, 800) / 6));

        Bitmap? first = null;
        var firstIndex = -1;
        await Task.Run(() =>
        {
            for (var i = 0; i < paths.Count && first is null; i++)
            {
                first = ImageCache.Get(paths[i], width, keepSmall: false);
                if (first is not null) firstIndex = i;
            }
        });

        if (!_restActive || token != _restToken || first is null) return;

        _restImages.Add(first);
        _restImageIndex = 0;
        ShowRestImage(first, 1200);

        var remaining = paths.Skip(firstIndex + 1).ToList();
        var others = await Task.Run(() =>
            remaining.Select(p => ImageCache.Get(p, width, keepSmall: false)).OfType<Bitmap>().ToList());

        if (!_restActive || token != _restToken) return;

        _restImages.AddRange(others);
        if (_restImages.Count > 1) _restSlideTimer?.Start();

        // As imagens dos cartões já cobrem tudo: o fundo normal (que fica por baixo) deixa de ser desenhado.
        await Task.Delay(1300);
        if (_restActive && token == _restToken) BgLayer.IsVisible = false;
    }

    // Troca a imagem de fundo com um fade cruzado.
    private void ShowRestImage(Bitmap bitmap, int milliseconds)
    {
        _restFade?.Complete(); // termina a troca anterior, se ainda estiver rolando

        var incoming = _restBack;
        var outgoing = _restFront;
        incoming.Source = bitmap;
        incoming.Opacity = 0;
        (_restFront, _restBack) = (incoming, outgoing);

        var from = outgoing.Opacity;
        _restFade = Tween.Run(milliseconds, t =>
        {
            var e = Tween.InOut(t);
            incoming.Opacity = e;
            outgoing.Opacity = from * (1 - e);
        }, () => outgoing.Source = null);
    }

    private void NextRestImage()
    {
        if (!_restActive || _restImages.Count < 2) return;

        _restImageIndex = (_restImageIndex + 1) % _restImages.Count;
        ShowRestImage(_restImages[_restImageIndex], 1500);
    }

    // Economia de recursos no repouso: nada se mexe, então o app só precisa acordar uma vez por minuto
    // (para trocar a hora) e a cada 12 s (para trocar a imagem). Tudo volta ao normal ao sair.
    private void SaveResources(bool resting)
    {
        if (resting)
        {
            _dockTimer.Stop();                              // animação do zoom das abas
            _saveTimer.Interval = TimeSpan.FromSeconds(30); // nada muda no repouso: não precisa conferir a cada 2 s
            ScheduleRestClock();
        }
        else
        {
            BgLayer.IsVisible = true;
            _saveTimer.Interval = TimeSpan.FromSeconds(2);
            _clockTimer.Interval = TimeSpan.FromSeconds(1);
            UpdateClock();
        }
    }

    // A hora só muda uma vez por minuto: o relógio acorda um instante depois da virada do minuto.
    private void ScheduleRestClock()
    {
        var now = DateTime.Now;
        var wait = 60_000 - (now.Second * 1000 + now.Millisecond) + 150;
        _clockTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(wait, 500, 60_500));
    }

    // Teclas no repouso: Esc sai; Ctrl+C copia o que estiver selecionado (ou tudo, se nada estiver).
    private void HandleRestKey(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            ExitRest();
            return;
        }

        var ctrl = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        if (e.Key == Key.C && ctrl && !HasRestSelection())
        {
            e.Handled = true;
            _ = CopyRestAsync();
        }
    }

    private bool HasRestSelection() =>
        new[] { RestTime, RestDate, RestWeather }.Any(block => !string.IsNullOrEmpty(block.SelectedText));

    private async Task CopyRestAsync()
    {
        var lines = new[] { RestTime.Text, RestDate.Text, RestWeather.Text }.Where(s => !string.IsNullOrWhiteSpace(s));
        var clipboard = Clipboard;
        if (clipboard is null) return;

        await clipboard.SetTextAsync(string.Join(Environment.NewLine, lines));

        var original = RestHint.Text;
        RestHint.Text = "Copiado";
        await Task.Delay(1400);
        RestHint.Text = original;
    }

    // ---------- Voltar / avançar uma etapa (como num navegador) ----------

    // Uma "etapa" é um estado da navegação: aba, cartão e se o cartão está aberto.
    private sealed record NavEntry(TabInfo Tab, CardInfo? Card, bool Interior);

    private readonly List<NavEntry> _history = new();
    private int _histPos = -1;
    private bool _navBusy;                   // true enquanto uma etapa está sendo restaurada (para não gravar de novo)

    private NavEntry CurrentNav() => new(Current, CurrentCard, _interiorOpen);

    // Chamado depois de cada navegação feita pelo usuário.
    private void RecordNav()
    {
        if (_navBusy) return;

        var entry = CurrentNav();
        if (_histPos >= 0 && _histPos < _history.Count && _history[_histPos] == entry) return;

        // Navegar depois de voltar descarta as etapas "à frente", como nos navegadores.
        if (_histPos < _history.Count - 1)
            _history.RemoveRange(_histPos + 1, _history.Count - _histPos - 1);

        _history.Add(entry);
        if (_history.Count > 100) _history.RemoveAt(0);
        _histPos = _history.Count - 1;
    }

    // A etapa ainda existe? (a aba ou o cartão pode ter sido excluído depois)
    private bool IsValidNav(NavEntry entry) =>
        _tabs.Contains(entry.Tab)
        && (entry.Card is null ? !entry.Interior : entry.Tab.Cards.Contains(entry.Card));

    private void GoHistory(int direction)
    {
        if (_restActive)
        {
            ExitRest(); // "voltar" sai do repouso primeiro
            return;
        }

        if (Overlay.IsVisible)
        {
            _overlayCancel?.Invoke(); // com um painel aberto, "voltar" fecha o painel
            return;
        }

        var now = CurrentNav();
        var index = _histPos + direction;

        // Pula etapas que não existem mais ou que seriam iguais ao que já está na tela.
        while (index >= 0 && index < _history.Count && (!IsValidNav(_history[index]) || _history[index] == now))
            index += direction;

        if (index < 0 || index >= _history.Count) return;

        _histPos = index;
        RestoreNav(_history[index]);
    }

    private void RestoreNav(NavEntry entry)
    {
        var wasOpen = _interiorOpen;
        var oldCardIndex = Current.CardIndex;
        var tabIndex = _tabs.IndexOf(entry.Tab);

        _navBusy = true;
        try
        {
            var tabChanged = tabIndex != _tabIndex;
            if (tabChanged)
            {
                _tabIndex = tabIndex;
                SwitchChrome();
            }

            if (entry.Card is not null)
                entry.Tab.CardIndex = Math.Max(0, entry.Tab.Cards.IndexOf(entry.Card));

            var dir = tabChanged ? 0 : Math.Sign(entry.Tab.CardIndex - oldCardIndex);

            if (!wasOpen && !entry.Interior)
            {
                AnimateCardChange(dir);
            }
            else if (!wasOpen)
            {
                Refresh();
                OpenInterior();
            }
            else if (!entry.Interior)
            {
                Refresh();
                CloseInterior();
            }
            else
            {
                TransitionInterior(dir == 0 ? 1 : dir);
            }
        }
        finally
        {
            _navBusy = false;
        }
    }

    // Botões extras do mouse: o de "voltar" (lateral, perto do polegar) volta, o de "avançar" avança.
    private void OnWindowPointerPressed(PointerPressedEventArgs e)
    {
        if (_diaryActive || _loginActive || !SessionLive) return; // Diário e login não participam do histórico de navegação

        var kind = e.GetCurrentPoint(this).Properties.PointerUpdateKind;

        if (kind == PointerUpdateKind.XButton1Pressed)
        {
            e.Handled = true;
            GoHistory(-1);
        }
        else if (kind == PointerUpdateKind.XButton2Pressed)
        {
            e.Handled = true;
            GoHistory(+1);
        }
    }
}
