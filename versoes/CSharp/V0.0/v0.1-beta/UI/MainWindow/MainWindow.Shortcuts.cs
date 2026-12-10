using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace NanoLeaf;

// Atalhos de teclado: lista, reconhecimento das teclas, edição pelo usuário (Configurações > Atalhos) e navegação por setas.
public partial class MainWindow
{
    /// <summary>Onde o atalho vale.</summary>
    [Flags]
    private enum ShortcutScope
    {
        Main = 1, // tela principal (carrossel)
        Card = 2, // dentro de um cartão
        Diary = 4, // dentro do espaço do Diário
    }

    /// <summary>
    /// Uma combinação de teclas já normalizada: Cmd (macOS) conta como Ctrl, o "+" do teclado numérico
    /// é o mesmo "+" da fileira de cima, e o Shift não conta em "+" e "-" (em vários teclados o "+" exige Shift).
    /// </summary>
    private readonly record struct Gesture(Key Code, KeyModifiers Mods)
    {
        public bool HasCtrlOrAlt => (Mods & (KeyModifiers.Control | KeyModifiers.Alt)) != 0;

        /// <summary>Null quando a tecla é só um modificador (Ctrl, Alt, Shift...): ainda falta a tecla de verdade.</summary>
        public static Gesture? From(Key key, KeyModifiers modifiers)
        {
            if (key is Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
                or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
                return null;

            var mods = KeyModifiers.None;
            if ((modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0) mods |= KeyModifiers.Control;
            if ((modifiers & KeyModifiers.Alt) != 0) mods |= KeyModifiers.Alt;
            if ((modifiers & KeyModifiers.Shift) != 0) mods |= KeyModifiers.Shift;

            if (key == Key.Add) key = Key.OemPlus;
            if (key == Key.Subtract) key = Key.OemMinus;
            if (key == Key.OemPlus || key == Key.OemMinus) mods &= ~KeyModifiers.Shift;

            return new Gesture(key, mods);
        }

        /// <summary>Texto guardado nas configurações, como "Ctrl+OemPlus" ou "Left".</summary>
        public string Serialize()
        {
            var parts = new List<string>();
            if ((Mods & KeyModifiers.Control) != 0) parts.Add("Ctrl");
            if ((Mods & KeyModifiers.Alt) != 0) parts.Add("Alt");
            if ((Mods & KeyModifiers.Shift) != 0) parts.Add("Shift");
            parts.Add(Code.ToString());
            return string.Join("+", parts);
        }

        public static bool TryParse(string? text, out Gesture gesture)
        {
            gesture = default;
            if (string.IsNullOrWhiteSpace(text)) return false;

            var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length == 0) return false;

            var mods = KeyModifiers.None;
            for (var i = 0; i < parts.Length - 1; i++)
            {
                switch (parts[i])
                {
                    case "Ctrl": mods |= KeyModifiers.Control; break;
                    case "Alt": mods |= KeyModifiers.Alt; break;
                    case "Shift": mods |= KeyModifiers.Shift; break;
                    default: return false;
                }
            }

            if (!Enum.TryParse<Key>(parts[^1], out var key)) return false;

            var normalized = From(key, mods);
            if (normalized is null) return false;

            gesture = normalized.Value;
            return true;
        }

        /// <summary>As "teclas" para mostrar, uma por quadradinho: ["Ctrl", "+"], ["Alt", "←"]...</summary>
        public string[] Labels()
        {
            var mac = OperatingSystem.IsMacOS();
            var list = new List<string>();
            if ((Mods & KeyModifiers.Control) != 0) list.Add(mac ? "⌘" : "Ctrl");
            if ((Mods & KeyModifiers.Alt) != 0) list.Add(mac ? "⌥" : "Alt");
            if ((Mods & KeyModifiers.Shift) != 0) list.Add(mac ? "⇧" : "Shift");
            list.Add(KeyLabel(Code));
            return list.ToArray();
        }

        private static string KeyLabel(Key key)
        {
            if (key >= Key.D0 && key <= Key.D9) return ((int)key - (int)Key.D0).ToString();
            if (key >= Key.NumPad0 && key <= Key.NumPad9) return "Num " + ((int)key - (int)Key.NumPad0);

            return key switch
            {
                Key.OemPlus => "+",
                Key.OemMinus => "-",
                Key.OemComma => ",",
                Key.OemPeriod => ".",
                Key.Left => "←",
                Key.Right => "→",
                Key.Up => "↑",
                Key.Down => "↓",
                Key.Space => "Espaço",
                Key.Enter => "Enter",
                Key.Back => "Backspace",
                Key.Delete => "Delete",
                Key.Tab => "Tab",
                Key.Escape => "Esc",
                _ => key.ToString(),
            };
        }
    }

    private sealed class ShortcutDef
    {
        public ShortcutDef(string id, string label, ShortcutScope scope, Gesture fallback, Action run)
        {
            Id = id;
            Label = label;
            Scope = scope;
            Default = fallback;
            Current = fallback;
            Run = run;
        }

        public string Id { get; }
        public string Label { get; }
        public ShortcutScope Scope { get; }
        public Gesture Default { get; }
        public Gesture Current { get; set; }
        public Action Run { get; }

        /// <summary>Desligado pelo usuário em Configurações > Atalhos: a combinação não faz nada.</summary>
        public bool Enabled { get; set; } = true;
    }

    private List<ShortcutDef> _shortcuts = new();
    private ShortcutDef? _capturing;      // atalho que está esperando a nova combinação (Configurações > Atalhos)
    private string? _shortcutMessage;     // aviso mostrado na página de atalhos (combinação recusada etc.)

    // Para criar um atalho novo, acrescente uma linha aqui: ele aparece sozinho em Configurações > Atalhos
    // (e ganha a edição). O "id" é o que fica salvo, então não o mude depois.
    private void BuildShortcuts()
    {
        static Gesture G(Key key, KeyModifiers mods = KeyModifiers.None) => new(key, mods);

        const ShortcutScope both = ShortcutScope.Main | ShortcutScope.Card;

        _shortcuts = new List<ShortcutDef>
        {
            new("new-card", "Criar cartão na aba atual", ShortcutScope.Main,
                G(Key.OemPlus, KeyModifiers.Control), () => _ = CreateCardAsync()),
            new("delete-card", "Excluir o cartão atual", ShortcutScope.Main,
                G(Key.OemMinus, KeyModifiers.Control), () => _ = DeleteCardAsync()),
            new("new-tab", "Criar aba", ShortcutScope.Main,
                G(Key.OemPlus, KeyModifiers.Alt), () => _ = CreateTabAsync()),
            new("delete-tab", "Excluir a aba atual", ShortcutScope.Main,
                G(Key.OemMinus, KeyModifiers.Alt), () => _ = DeleteCurrentTabAsync()),
            new("prev-card", "Cartão anterior", both,
                G(Key.Left), () => StepCard(-1)),
            new("next-card", "Próximo cartão", both,
                G(Key.Right), () => StepCard(+1)),
            new("prev-card-typing", "Cartão anterior (funciona até digitando)", both,
                G(Key.Left, KeyModifiers.Control | KeyModifiers.Alt), () => StepCard(-1)),
            new("next-card-typing", "Próximo cartão (funciona até digitando)", both,
                G(Key.Right, KeyModifiers.Control | KeyModifiers.Alt), () => StepCard(+1)),
            new("back", "Voltar uma etapa (também o botão lateral do mouse)", both,
                G(Key.Left, KeyModifiers.Alt), () => GoHistory(-1)),
            new("forward", "Avançar uma etapa (também o botão lateral do mouse)", both,
                G(Key.Right, KeyModifiers.Alt), () => GoHistory(+1)),
            new("open-diary", "Abrir / fechar o Diário", both | ShortcutScope.Diary,
                G(Key.Z, KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Shift), ToggleDiary),
            new("switch-profile", "Trocar de perfil (volta para a tela de login; só na tela principal)", ShortcutScope.Main,
                G(Key.Escape), SwitchProfile),
            new("open-card", "Abrir o cartão atual", ShortcutScope.Main,
                G(Key.Enter), OpenCurrentCard),
            new("quick-search", "Busca rápida: procurar cartões em todas as abas (o mesmo atalho fecha)", both,
                G(Key.Q, KeyModifiers.Alt), ToggleSearch),
        };

        foreach (var shortcut in _shortcuts)
        {
            if (_settings.Shortcuts.TryGetValue(shortcut.Id, out var saved) && Gesture.TryParse(saved, out var gesture))
                shortcut.Current = gesture;

            shortcut.Enabled = !_settings.DisabledShortcuts.Contains(shortcut.Id);
        }

        ShortcutsResetAll.Click += (_, _) =>
        {
            foreach (var shortcut in _shortcuts)
            {
                shortcut.Current = shortcut.Default;
                shortcut.Enabled = true;
            }

            _capturing = null;
            _shortcutMessage = null;
            SaveShortcuts();
            BuildShortcutsPage();
        };
    }

    // Seta para a esquerda/direita: troca de cartão no carrossel ou, dentro de um cartão, vai para o vizinho.
    private void StepCard(int step)
    {
        if (_interiorOpen)
        {
            if (InteriorPage.Opacity < 1) return; // ainda abrindo o cartão: espera terminar a animação

            NavigateInterior(step);
        }
        else
        {
            MoveCard(step);
        }
    }

    private bool IsTypingInTextBox() => FocusManager?.GetFocusedElement() is TextBox;

    // A tecla pressionada é a combinação (ligada) deste atalho?
    private bool IsShortcut(string id, KeyEventArgs e)
    {
        var pressed = Gesture.From(e.Key, e.KeyModifiers);
        if (pressed is null) return false;

        var shortcut = _shortcuts.FirstOrDefault(s => s.Id == id);
        return shortcut is { Enabled: true } && shortcut.Current == pressed.Value;
    }

    // Enter na tela principal: abre o cartão atual (como clicar nele).
    private void OpenCurrentCard()
    {
        if (CurrentCard is null || _interiorOpen) return;

        Refresh(); // seta e Enter bem rápidos: o carrossel ainda estava trocando, então mostra o cartão certo antes
        OpenInterior();
    }

    // Chamado antes de qualquer tecla chegar aos controles (fase "tunnel").
    private void OnShortcutKey(KeyEventArgs e)
    {
        if (_capturing is not null)
        {
            CaptureKey(e);
            return;
        }

        if (_loginActive)
        {
            HandleLoginKey(e); // tela de login: só ← → (trocar de perfil) e Enter; nenhum atalho do app vale
            return;
        }

        if (!SessionLive) return;

        if (_restActive)
        {
            HandleRestKey(e); // no repouso só valem Esc e Ctrl+C
            return;
        }

        if (Overlay.IsVisible)
        {
            // Com um painel aberto não vale nenhum atalho; só a busca rápida fecha com o mesmo atalho que a abre.
            if (SearchPanel.IsVisible && IsShortcut("quick-search", e))
            {
                e.Handled = true;
                CloseSearch();
            }

            return;
        }

        var pressed = Gesture.From(e.Key, e.KeyModifiers);
        if (pressed is null) return;

        var scope = _diaryActive ? ShortcutScope.Diary : _interiorOpen ? ShortcutScope.Card : ShortcutScope.Main;
        var typing = IsTypingInTextBox();

        foreach (var shortcut in _shortcuts)
        {
            if (!shortcut.Enabled || (shortcut.Scope & scope) == 0 || shortcut.Current != pressed.Value) continue;

            // Teclas soltas (as setas, por exemplo) não valem enquanto se digita: elas movem o cursor do texto.
            if (typing && !shortcut.Current.HasCtrlOrAlt) continue;

            e.Handled = true;
            shortcut.Run();
            return;
        }
    }

    // ---------- Edição dos atalhos (Configurações > Atalhos) ----------

    private void StartCapture(ShortcutDef shortcut)
    {
        _capturing = shortcut;
        _shortcutMessage = null;
        BuildShortcutsPage();
    }

    private void CaptureKey(KeyEventArgs e)
    {
        e.Handled = true; // nada do que se digita aqui pode acionar outra coisa

        var target = _capturing!;

        if (e.Key == Key.Escape)
        {
            _capturing = null;
            _shortcutMessage = null;
            BuildShortcutsPage();
            return;
        }

        var pressed = Gesture.From(e.Key, e.KeyModifiers);
        if (pressed is null) return; // só um modificador: espera a tecla de verdade

        var problem = CheckGesture(pressed.Value, target);
        if (problem is not null)
        {
            _shortcutMessage = problem; // continua esperando outra combinação
            BuildShortcutsPage();
            return;
        }

        target.Current = pressed.Value;
        _capturing = null;
        _shortcutMessage = null;
        SaveShortcuts();
        BuildShortcutsPage();
    }

    // Devolve o motivo de a combinação não poder ser usada, ou null se está tudo certo.
    private string? CheckGesture(Gesture gesture, ShortcutDef target)
    {
        var mods = gesture.Mods;

        if (gesture.Code == Key.F4 && (mods & KeyModifiers.Alt) != 0)
            return "Alt + F4 fecha a janela no sistema. Escolha outra combinação.";

        if (!gesture.HasCtrlOrAlt)
        {
            var plainOk = gesture.Code == Key.Left || gesture.Code == Key.Right
                          || gesture.Code == Key.Up || gesture.Code == Key.Down
                          || gesture.Code == Key.Escape // só pelo padrão (o Esc cancela a captura)
                          || gesture.Code == Key.Enter
                          || (gesture.Code >= Key.F1 && gesture.Code <= Key.F12);

            if (!plainOk)
                return "Use Ctrl ou Alt junto com a tecla: teclas soltas atrapalhariam a digitação (só as setas, Enter e F1 a F12 valem sozinhas).";
        }
        else
        {
            var onlyCtrl = (mods & KeyModifiers.Control) != 0 && (mods & KeyModifiers.Alt) == 0;
            var textCommand = gesture.Code == Key.A || gesture.Code == Key.C || gesture.Code == Key.V
                              || gesture.Code == Key.X || gesture.Code == Key.Z || gesture.Code == Key.Y;

            if (onlyCtrl && textCommand)
                return "Essa combinação é de copiar, colar ou desfazer e atrapalharia os campos de texto.";
        }

        foreach (var other in _shortcuts)
        {
            if (ReferenceEquals(other, target) || !other.Enabled || other.Current != gesture) continue;
            if ((other.Scope & target.Scope) == 0) continue; // em telas diferentes, pode repetir

            return $"Essa combinação já é usada em “{other.Label}”. Escolha outra.";
        }

        return null;
    }

    // Guarda só o que difere do padrão (combinações trocadas e atalhos desligados).
    private void SaveShortcuts()
    {
        _settings.Shortcuts.Clear();
        _settings.DisabledShortcuts.Clear();

        foreach (var shortcut in _shortcuts)
        {
            if (shortcut.Current != shortcut.Default)
                _settings.Shortcuts[shortcut.Id] = shortcut.Current.Serialize();

            if (!shortcut.Enabled)
                _settings.DisabledShortcuts.Add(shortcut.Id);
        }

        _settings.Save();
    }

    private void BuildShortcutsPage()
    {
        ShortcutsMessage.Text = _shortcutMessage ?? string.Empty;
        ShortcutsMessage.IsVisible = !string.IsNullOrEmpty(_shortcutMessage);

        ShortcutsList.Children.Clear();

        for (var i = 0; i < _shortcuts.Count; i++)
        {
            var shortcut = _shortcuts[i];
            var capturing = ReferenceEquals(_capturing, shortcut);

            Control keys;
            if (capturing)
            {
                keys = new TextBlock
                {
                    Text = "Pressione as teclas…  (Esc cancela)",
                    FontSize = 12,
                    Foreground = Brush.Parse("#E8B993"),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(6, 4),
                };
            }
            else
            {
                var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                foreach (var part in shortcut.Current.Labels())
                    chips.Children.Add(KeyChip(part));

                keys = chips;
            }

            var keysButton = new Button { Content = keys, IsEnabled = shortcut.Enabled };
            keysButton.Classes.Add("keys");
            SetSelected(keysButton, capturing);
            ToolTip.SetTip(keysButton, "Clique e pressione a nova combinação");
            keysButton.Click += (_, _) => StartCapture(shortcut);

            var reset = new Button
            {
                Content = "↺",
                Width = 36,
                Height = 36,
                Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                IsEnabled = shortcut.Current != shortcut.Default,
                Margin = new Thickness(8, 0, 0, 0),
            };
            reset.Classes.Add("pill");
            ToolTip.SetTip(reset, "Restaurar o padrão");
            reset.Click += (_, _) =>
            {
                var problem = CheckGesture(shortcut.Default, shortcut);
                if (problem is not null)
                {
                    _shortcutMessage = problem;
                }
                else
                {
                    shortcut.Current = shortcut.Default;
                    _shortcutMessage = null;
                    SaveShortcuts();
                }

                BuildShortcutsPage();
            };

            // Ligar / desligar o atalho (desligado, a combinação não faz nada)
            var toggle = new ToggleSwitch
            {
                IsChecked = shortcut.Enabled,
                OnContent = string.Empty,
                OffContent = string.Empty,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0),
            };
            ToolTip.SetTip(toggle, shortcut.Enabled ? "Ligado: clique para desligar este atalho" : "Desligado: clique para ligar");
            toggle.IsCheckedChanged += (_, _) =>
            {
                var on = toggle.IsChecked == true;
                if (on == shortcut.Enabled) return;

                if (on)
                {
                    // Ao ligar, a combinação não pode bater com outro atalho ligado.
                    shortcut.Enabled = true;
                    var problem = CheckGesture(shortcut.Current, shortcut);
                    if (problem is not null)
                    {
                        shortcut.Enabled = false;
                        _shortcutMessage = problem + " (Troque a combinação de um dos dois antes de ligar.)";
                        BuildShortcutsPage();
                        return;
                    }
                }
                else
                {
                    shortcut.Enabled = false;
                    if (ReferenceEquals(_capturing, shortcut)) _capturing = null;
                }

                _shortcutMessage = null;
                SaveShortcuts();
                BuildShortcutsPage();
            };

            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), MinHeight = 46 };
            row.Children.Add(new TextBlock
            {
                Text = shortcut.Label,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0),
                Opacity = shortcut.Enabled ? 1 : 0.5,
            });
            keysButton.Opacity = shortcut.Enabled ? 1 : 0.45;
            Grid.SetColumn(keysButton, 1);
            Grid.SetColumn(reset, 2);
            Grid.SetColumn(toggle, 3);
            row.Children.Add(keysButton);
            row.Children.Add(reset);
            row.Children.Add(toggle);
            ShortcutsList.Children.Add(row);

            if (i < _shortcuts.Count - 1)
                ShortcutsList.Children.Add(new Border { Height = 1, Background = Brush.Parse("#232927") });
        }
    }

    private static Border KeyChip(string text) => new()
    {
        Padding = new Thickness(10, 4),
        MinWidth = 32,
        CornerRadius = new CornerRadius(8),
        Background = Brush.Parse("#1D2321"),
        BorderBrush = Brush.Parse("#2E3532"),
        BorderThickness = new Thickness(1),
        Child = new TextBlock
        {
            Text = text,
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
        },
    };
}
