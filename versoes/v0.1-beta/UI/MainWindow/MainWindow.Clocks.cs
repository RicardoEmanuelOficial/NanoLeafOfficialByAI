using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ShapePath = Avalonia.Controls.Shapes.Path;

namespace NanoLeaf;

// Relógios da dock: timer, alarme e pomodoro.
// "+ Relógio" (junto de "+ Aba" e "+ Cartão") abre o painel; os relógios ficam na ponta direita da dock, depois dos
// botões (dentro do TailPanel, então acompanham o zoom das abas junto com eles).
// Clique no relógio: iniciar / pausar (alarme: ligar / desligar; tocando: parar o toque).
// Botão direito: reiniciar, pular etapa (pomodoro), editar, excluir.
// Ficam no state.json do perfil (salvos junto com as abas) e continuam certos depois de fechar e abrir o app.
public partial class MainWindow
{
    private sealed record ClockChip(Button Button, TextBlock Text, ShapePath Icon, ShapePath PauseMark);

    private readonly List<DockClock> _clocks = new();
    private readonly Dictionary<string, ClockChip> _clockChips = new();

    // Só roda enquanto algum relógio está contando ou com alarme ligado (meio segundo: a contagem não "pula" números).
    private readonly DispatcherTimer _dockClockTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };

    // Tocando: o som repete (a cada 4 s, ou ao terminar se for mais longo) por até um minuto, ou até clicar no relógio
    // (ou no aviso).
    private readonly DispatcherTimer _ringTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly HashSet<string> _ringing = new();
    private readonly Dictionary<string, Action> _ringToasts = new();
    private DateTime _ringStarted;

    private static readonly TimeSpan RingFor = TimeSpan.FromSeconds(60);

    // Passou mais que isso da hora (app fechado, computador dormindo): avisa sem tocar.
    private static readonly TimeSpan MissedAfter = TimeSpan.FromMinutes(10);

    private const string ClockAccent = "#E8B993";
    private const string ClockIdle = "#9AA29E";
    private const string ClockOnRing = "#2B1B0F";

    // Painel
    private DockClock? _clockEditing;          // null = relógio novo
    private ClockKind _clockPanelKind = ClockKind.Timer;
    private ClockKind _lastClockKind = ClockKind.Timer;
    private readonly Dictionary<ClockKind, Button> _clockKindTiles = new();

    private static string ClockKindName(ClockKind kind) => kind switch
    {
        ClockKind.Alarm => "Alarme",
        ClockKind.Pomodoro => "Pomodoro",
        _ => "Timer",
    };

    private static string ClockKindHint(ClockKind kind) => kind switch
    {
        ClockKind.Alarm => "Toca num horário",
        ClockKind.Pomodoro => "Foco e pausas",
        _ => "Contagem regressiva",
    };

    private static string PhaseName(PomodoroPhase phase) => phase switch
    {
        PomodoroPhase.ShortBreak => "Pausa",
        PomodoroPhase.LongBreak => "Pausa longa",
        _ => "Foco",
    };

    // Ícones desenhados (16 × 16): cronômetro, sino e tomate.
    private static string ClockIconData(ClockKind kind) => kind switch
    {
        ClockKind.Alarm => "M 4,11.5 L 4,7.5 A 4,4 0 0 1 12,7.5 L 12,11.5 L 13.5,12.5 L 2.5,12.5 Z M 6.5,14.5 L 9.5,14.5 M 8,2 L 8,3.5",
        ClockKind.Pomodoro => "M 14,9.5 A 6,5.5 0 1 1 2,9.5 A 6,5.5 0 1 1 14,9.5 Z M 8,4 L 8,1.5 M 5.5,4.6 L 8,4 L 10.5,4.6",
        _ => "M 13.5,9.5 A 5.5,5.5 0 1 1 2.5,9.5 A 5.5,5.5 0 1 1 13.5,9.5 Z M 6.5,1.5 L 9.5,1.5 M 8,1.5 L 8,4 M 8,9.5 L 8,6.5 M 12.2,4.6 L 13.2,3.6",
    };

    // ---------- Início ----------

    private void InitClocks()
    {
        NewClockButton.Click += (_, _) => OpenClockPanel(null);

        _dockClockTimer.Tick += (_, _) => TickClocks();
        _ringTimer.Tick += (_, _) => RepeatRing();

        InitClockPanel();
        BuildClockStrip();

        // Saiu do perfil (ou fechou o app): nenhum som continua tocando.
        _sessionCleanup.Add(AlertSound.Stop);

        // Um timer que terminou (ou um alarme que passou) com o app fechado é tratado já na primeira volta.
        TickClocks();
        UpdateClockTimer();
    }

    private void ClocksChanged()
    {
        BuildClockStrip();
        UpdateClockTimer();
    }

    private void UpdateClockTimer()
    {
        if (SessionLive && _clocks.Any(c => c.Active)) _dockClockTimer.Start();
        else _dockClockTimer.Stop();
    }

    // ---------- Relógios na dock ----------

    private void BuildClockStrip()
    {
        ClockStrip.Children.Clear();
        _clockChips.Clear();

        // Divisória entre "+ Relógio" e os relógios (a mesma que separa as abas de "+ Aba").
        if (_clocks.Count > 0)
        {
            ClockStrip.Children.Add(new Border
            {
                Width = 1,
                Height = 28,
                Background = Brush.Parse("#2A302D"),
                Margin = new Thickness(4, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
        }

        foreach (var clock in _clocks)
        {
            var chip = MakeClockChip(clock);
            _clockChips[clock.Id] = chip;
            ClockStrip.Children.Add(chip.Button);
        }

        ClockStrip.IsVisible = _clocks.Count > 0;

        var full = _clocks.Count >= DockClock.MaxClocks;
        NewClockButton.Opacity = full ? 0.5 : 1;
        ToolTip.SetTip(NewClockButton, full
            ? $"A dock já tem {DockClock.MaxClocks} relógios (o máximo). Exclua um para criar outro."
            : "Novo relógio na dock: timer, alarme ou pomodoro");

        UpdateClockTexts(DateTime.Now);
    }

    private ClockChip MakeClockChip(DockClock clock)
    {
        var icon = new ShapePath
        {
            Data = Geometry.Parse(ClockIconData(clock.Kind)),
            StrokeThickness = 1.6,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Width = 16,
            Height = 16,
            Stretch = Stretch.None,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var text = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 180,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        // Duas barrinhas: pausado.
        var pause = new ShapePath
        {
            Data = Geometry.Parse("M 2,1 L 2,9 M 6,1 L 6,9"),
            StrokeThickness = 2,
            StrokeLineCap = PenLineCap.Round,
            Width = 8,
            Height = 10,
            Stretch = Stretch.None,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 7,
            Children = { icon, text, pause },
        };

        var button = new Button { Content = content, VerticalAlignment = VerticalAlignment.Center };
        button.Classes.Add("clockchip");
        button.Click += (_, _) => OnClockChipClick(clock);
        button.ContextMenu = BuildClockMenu(clock);

        return new ClockChip(button, text, icon, pause);
    }

    // Texto, cores e dica de cada relógio. Chamado a cada meio segundo enquanto algum está contando.
    private void UpdateClockTexts(DateTime now)
    {
        foreach (var clock in _clocks)
        {
            if (!_clockChips.TryGetValue(clock.Id, out var chip)) continue;

            var ringing = _ringing.Contains(clock.Id);
            var label = ClockLabel(clock, now);
            if (chip.Text.Text != label) chip.Text.Text = label;

            var on = clock.Active || clock.Paused;
            var color = ringing ? ClockOnRing : clock.Active ? ClockAccent : ClockIdle;
            chip.Icon.Stroke = Brush.Parse(color);
            chip.PauseMark.Stroke = Brush.Parse(ringing ? ClockOnRing : ClockIdle);
            chip.PauseMark.IsVisible = clock.Paused && !ringing;
            chip.Text.Opacity = ringing || on ? 1 : 0.65;

            if (ringing) { if (!chip.Button.Classes.Contains("ringing")) chip.Button.Classes.Add("ringing"); }
            else chip.Button.Classes.Remove("ringing");

            ToolTip.SetTip(chip.Button, ClockTip(clock, ringing));
        }
    }

    private string ClockLabel(DockClock clock, DateTime now)
    {
        var name = clock.Name.Length > 0 ? " · " + clock.Name : string.Empty;

        return clock.Kind switch
        {
            ClockKind.Alarm => FormatAlarm(clock.AlarmMinutes) + name,
            ClockKind.Pomodoro => $"{PhaseName(clock.Phase)} {DockClock.FormatSeconds(clock.Remaining(now))}",
            _ => DockClock.FormatSeconds(clock.Remaining(now)) + name,
        };
    }

    private string ClockTip(DockClock clock, bool ringing)
    {
        var title = ClockTitle(clock);
        if (ringing) return $"{title}: tocando · clique para parar";

        var state = clock.Kind switch
        {
            ClockKind.Alarm when clock.AlarmOn && clock.NextRing is { } next =>
                $"ligado · toca {(next.Date == DateTime.Today ? "hoje" : "amanhã")} às {FormatAlarm(clock.AlarmMinutes)}" +
                (clock.AlarmRepeat ? " (todo dia)" : ""),
            ClockKind.Alarm => "desligado",
            ClockKind.Pomodoro => (clock.Running ? "contando" : clock.Paused ? "pausado" : "parado") +
                                  $" · {clock.FocusDone % Math.Max(1, clock.LongBreakEvery)} de {clock.LongBreakEvery} focos até a pausa longa",
            _ => (clock.Running ? "contando" : clock.Paused ? "pausado" : "parado") + $" · {DockClock.Describe(clock.TimerSeconds)}",
        };

        var action = clock.Kind == ClockKind.Alarm
            ? clock.AlarmOn ? "desligar" : "ligar"
            : clock.Running ? "pausar" : "iniciar";

        return $"{title}: {state}\nClique para {action} · botão direito: mais opções";
    }

    private static string ClockTitle(DockClock clock) =>
        clock.Name.Length > 0 ? clock.Name : ClockKindName(clock.Kind);

    // Hora do alarme no formato do relógio do app (12 ou 24 horas).
    private string FormatAlarm(int minutes)
    {
        var time = DateTime.Today.AddMinutes(minutes);
        return _settings.Use12HourClock
            ? time.ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture)
            : time.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
    }

    // ---------- Clique e menu ----------

    private void OnClockChipClick(DockClock clock)
    {
        if (_ringing.Contains(clock.Id))
        {
            StopRinging(clock.Id);
            return;
        }

        var now = DateTime.Now;

        if (clock.Kind == ClockKind.Alarm)
        {
            if (clock.AlarmOn)
            {
                clock.Disarm();
            }
            else
            {
                clock.Arm(now);
                ShowToast(ClockTitle(clock), AlarmArmedText(clock));
            }
        }
        else if (clock.Running)
        {
            clock.Pause(now);
        }
        else
        {
            clock.Start(now);
        }

        ClocksChanged();
    }

    private ContextMenu BuildClockMenu(DockClock clock)
    {
        var menu = new ContextMenu();

        MenuItem Item(string header, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
            return item;
        }

        // O menu é montado de novo a cada mudança (ClocksChanged), então o texto acompanha o estado.
        if (_ringing.Contains(clock.Id)) Item("Parar o toque", () => StopRinging(clock.Id));

        if (clock.Kind == ClockKind.Alarm)
        {
            Item(clock.AlarmOn ? "Desligar" : "Ligar", () => OnClockChipClick(clock));
        }
        else
        {
            Item(clock.Running ? "Pausar" : clock.Paused ? "Continuar" : "Iniciar", () => OnClockChipClick(clock));

            var started = clock.Running || clock.Paused
                          || (clock.Kind == ClockKind.Pomodoro && (clock.Phase != PomodoroPhase.Focus || clock.FocusDone > 0));
            Item("Reiniciar", () =>
            {
                StopRinging(clock.Id);
                clock.Reset();
                ClocksChanged();
            }, started);

            if (clock.Kind == ClockKind.Pomodoro)
            {
                Item(clock.Phase == PomodoroPhase.Focus ? "Pular para a pausa" : "Pular para o foco", () =>
                {
                    StopRinging(clock.Id);
                    var wasRunning = clock.Running;
                    clock.NextPhase();
                    if (wasRunning) clock.Start(DateTime.Now);
                    ClocksChanged();
                });
            }
        }

        Item("Editar…", () => OpenClockPanel(clock));

        var delete = Item("Excluir", () => _ = DeleteClockAsync(clock));
        delete.Foreground = Brush.Parse("#E5736B");

        return menu;
    }

    private async Task DeleteClockAsync(DockClock clock)
    {
        // Só pergunta se ele está em uso (contando, pausado ou com alarme ligado).
        if (clock.Active || clock.Paused)
        {
            var sure = await ConfirmAsync("Excluir relógio", $"Excluir “{ClockTitle(clock)}” da dock? Ele está em uso.", "Excluir");
            if (!sure) return;
        }

        StopRinging(clock.Id);
        _clocks.Remove(clock);
        ClocksChanged();
    }

    // ---------- Contagem, alarme e toque ----------

    private void TickClocks()
    {
        if (!SessionLive) return;

        var now = DateTime.Now;
        var changed = false;

        foreach (var clock in _clocks.ToList())
        {
            if (clock.Kind == ClockKind.Alarm)
            {
                if (!clock.AlarmOn || clock.NextRing is not { } ring || now < ring) continue;

                changed = true;
                var missed = now - ring >= MissedAfter;
                var time = FormatAlarm(clock.AlarmMinutes);

                if (clock.AlarmRepeat) clock.NextRing = clock.NextOccurrence(now);
                else clock.Disarm();

                if (missed)
                    ShowToast(ClockTitle(clock), $"O alarme das {time} passou enquanto o app estava fechado.", 20);
                else
                    Ring(clock, $"Alarme das {time}." + (clock.AlarmRepeat ? " Ele toca de novo amanhã." : ""));

                continue;
            }

            if (clock.EndsAt is not { } end || now < end) continue;

            changed = true;
            var late = now - end >= MissedAfter;
            var endedAt = end.ToString("HH:mm");

            if (clock.Kind == ClockKind.Timer)
            {
                clock.Reset();
                var text = $"O timer de {DockClock.Describe(clock.TimerSeconds)} terminou";

                if (late) ShowToast(ClockTitle(clock), $"{text} às {endedAt}, com o app fechado.", 20);
                else Ring(clock, text + ".");
                continue;
            }

            // Pomodoro: passa para a próxima etapa.
            var finished = clock.Phase;
            clock.NextPhase();

            var auto = clock.AutoContinue && !late;
            if (auto) clock.Start(now);

            var next = clock.Phase == PomodoroPhase.Focus
                ? $"Hora de focar por {clock.FocusMinutes} min."
                : $"Hora da {(clock.Phase == PomodoroPhase.LongBreak ? "pausa longa" : "pausa")} de {clock.PhaseSeconds / 60} min.";
            var message = (finished == PomodoroPhase.Focus ? "Foco concluído! " : "Pausa terminada. ") + next +
                          (auto ? string.Empty : " Clique no relógio para começar.");

            if (late) ShowToast(ClockTitle(clock), $"Uma etapa terminou às {endedAt}, com o app fechado. {next}", 20);
            else Ring(clock, message);
        }

        if (changed) ClocksChanged();
        else UpdateClockTexts(now);
    }

    private void Ring(DockClock clock, string message)
    {
        var id = clock.Id;

        if (_ringToasts.Remove(id, out var previous)) previous();
        _ringing.Add(id);

        // O aviso fica até um minuto; fechar o aviso (clique) também para o toque.
        _ringToasts[id] = ShowToast(ClockTitle(clock), message, (int)RingFor.TotalSeconds, () =>
        {
            _ringToasts.Remove(id);
            StopRinging(id);
        });

        // O som escolhido em Aparência > Som dos relógios. Ele se repete depois de terminar (no mínimo a cada 4 s),
        // então um som importado longo não é cortado no meio pela repetição.
        _soundPreviewing = false;
        var file = ClockSounds.FileFor(_settings.ClockSound);
        AlertSound.Play(file);

        _ringTimer.Interval = TimeSpan.FromSeconds(Math.Max(4, ClockSounds.DurationSeconds(file) + 1.5));
        _ringStarted = DateTime.Now;
        _ringTimer.Start();
    }

    private void RepeatRing()
    {
        if (_ringing.Count == 0 || DateTime.Now - _ringStarted >= RingFor)
        {
            _ringTimer.Stop(); // depois de um minuto o som para; o aviso some sozinho e leva o destaque junto
            return;
        }

        AlertSound.Play(ClockSounds.FileFor(_settings.ClockSound));
    }

    private void StopRinging(string id)
    {
        if (!_ringing.Remove(id)) return;

        if (_ringToasts.Remove(id, out var close)) close();
        if (_ringing.Count == 0)
        {
            _ringTimer.Stop();
            AlertSound.Stop(); // um som longo para na hora
        }

        BuildClockStrip(); // tira o destaque e atualiza o menu
    }

    private string AlarmArmedText(DockClock clock)
    {
        var when = clock.NextRing is { } next && next.Date == DateTime.Today ? "hoje" : "amanhã";
        return $"Alarme ligado: toca {when} às {FormatAlarm(clock.AlarmMinutes)}" + (clock.AlarmRepeat ? " e todos os dias." : ".");
    }

    // ---------- Painel (criar e editar) ----------

    private void InitClockPanel()
    {
        foreach (var kind in Enum.GetValues<ClockKind>())
        {
            var tile = MakeTile(ClockKindName(kind), ClockKindHint(kind));
            tile.Margin = new Thickness(0, 0, 8, 8);
            tile.Padding = new Thickness(12, 10);
            tile.VerticalAlignment = VerticalAlignment.Stretch;
            tile.VerticalContentAlignment = VerticalAlignment.Top;

            var picked = kind;
            tile.Click += (_, _) => SelectClockKind(picked);

            ClockKindPicker.Children.Add(tile);
            _clockKindTiles[kind] = tile;
        }

        // Atalhos de duração do timer
        foreach (var (label, seconds) in new[] { ("1 min", 60), ("5 min", 300), ("10 min", 600), ("15 min", 900), ("30 min", 1800), ("1 h", 3600) })
        {
            var preset = new Button { Content = label, Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(12, 6) };
            preset.Classes.Add("pill");
            preset.Click += (_, _) => SetTimerBoxes(seconds);
            TimerPresets.Children.Add(preset);
        }

        ClockCancel.Click += (_, _) => CloseClockPanel();
        ClockSave.Click += (_, _) => SaveClockPanel();
        ClockDelete.Click += (_, _) =>
        {
            var clock = _clockEditing;
            CloseClockPanel();
            if (clock is not null) _ = DeleteClockAsync(clock);
        };

        Ui.Hook(ClockNameBox, e =>
        {
            if (e.Key != Avalonia.Input.Key.Enter) return;
            e.Handled = true;
            SaveClockPanel();
        });
    }

    private void SetTimerBoxes(int seconds)
    {
        TimerHoursBox.Value = seconds / 3600;
        TimerMinutesBox.Value = seconds / 60 % 60;
        TimerSecondsBox.Value = seconds % 60;
    }

    private void OpenClockPanel(DockClock? clock)
    {
        if (!SessionLive) return;

        if (clock is null && _clocks.Count >= DockClock.MaxClocks)
        {
            ShowToast("Relógios", $"A dock comporta até {DockClock.MaxClocks} relógios. Exclua um (botão direito nele) para criar outro.");
            return;
        }

        _clockEditing = clock;
        var source = clock ?? new DockClock { Kind = _lastClockKind };

        ClockPanelTitle.Text = clock is null ? "Novo relógio" : "Editar relógio";
        ClockNameBox.Text = source.Name;
        SetTimerBoxes(source.TimerSeconds);
        AlarmHourBox.Value = source.AlarmMinutes / 60;
        AlarmMinuteBox.Value = source.AlarmMinutes % 60;
        AlarmRepeatCheck.IsChecked = source.AlarmRepeat;
        PomoFocusBox.Value = source.FocusMinutes;
        PomoShortBox.Value = source.ShortBreakMinutes;
        PomoLongBox.Value = source.LongBreakMinutes;
        PomoEveryBox.Value = source.LongBreakEvery;
        PomoAutoCheck.IsChecked = source.AutoContinue;
        ClockDelete.IsVisible = clock is not null;
        ClockPanelError.IsVisible = false;

        // Um alarme novo já vem com a próxima hora cheia.
        if (clock is null)
        {
            var nextHour = DateTime.Now.AddHours(1);
            AlarmHourBox.Value = nextHour.Hour;
            AlarmMinuteBox.Value = 0;
        }

        SelectClockKind(source.Kind);
        ShowPanel(ClockPanel, CloseClockPanel);
    }

    private void SelectClockKind(ClockKind kind)
    {
        _clockPanelKind = kind;

        foreach (var (key, tile) in _clockKindTiles)
            SetSelected(tile, key == kind);

        TimerSection.IsVisible = kind == ClockKind.Timer;
        AlarmSection.IsVisible = kind == ClockKind.Alarm;
        PomodoroSection.IsVisible = kind == ClockKind.Pomodoro;
        ClockPanelError.IsVisible = false;

        ClockSave.Content = _clockEditing is not null ? "Salvar"
            : kind == ClockKind.Alarm ? "Criar e ligar"
            : "Criar e iniciar";
    }

    private static int BoxValue(Stepper box) => box.Value;

    private void SaveClockPanel()
    {
        var kind = _clockPanelKind;
        var timerSeconds = BoxValue(TimerHoursBox) * 3600 + BoxValue(TimerMinutesBox) * 60 + BoxValue(TimerSecondsBox);

        if (kind == ClockKind.Timer && timerSeconds <= 0)
        {
            ClockPanelError.Text = "Escolha uma duração maior que zero.";
            ClockPanelError.IsVisible = true;
            return;
        }

        var isNew = _clockEditing is null;
        var clock = _clockEditing ?? new DockClock();

        var before = (clock.Kind, clock.TimerSeconds, clock.AlarmMinutes, clock.AlarmRepeat,
                      clock.FocusMinutes, clock.ShortBreakMinutes, clock.LongBreakMinutes, clock.LongBreakEvery);
        var wasRunning = clock.Running;

        clock.Kind = kind;
        clock.Name = ClockNameBox.Text?.Trim() ?? string.Empty;
        clock.TimerSeconds = timerSeconds;
        clock.AlarmMinutes = BoxValue(AlarmHourBox) * 60 + BoxValue(AlarmMinuteBox);
        clock.AlarmRepeat = AlarmRepeatCheck.IsChecked == true;
        clock.FocusMinutes = BoxValue(PomoFocusBox);
        clock.ShortBreakMinutes = BoxValue(PomoShortBox);
        clock.LongBreakMinutes = BoxValue(PomoLongBox);
        clock.LongBreakEvery = BoxValue(PomoEveryBox);
        clock.AutoContinue = PomoAutoCheck.IsChecked == true;
        clock.Sanitized();

        var after = (clock.Kind, clock.TimerSeconds, clock.AlarmMinutes, clock.AlarmRepeat,
                     clock.FocusMinutes, clock.ShortBreakMinutes, clock.LongBreakMinutes, clock.LongBreakEvery);

        // Mudou o tipo ou a configuração: começa de novo com a configuração nova. Só o nome: nada muda na contagem.
        var now = DateTime.Now;
        if (isNew || before != after)
        {
            StopRinging(clock.Id);

            if (kind == ClockKind.Alarm)
            {
                clock.EndsAt = null;
                clock.PausedSeconds = null;
                clock.Arm(now); // salvar um horário liga o alarme
            }
            else
            {
                clock.Disarm();
                clock.Reset();
                if (isNew || wasRunning) clock.Start(now);
            }
        }

        if (isNew) _clocks.Add(clock);
        _lastClockKind = kind;

        CloseClockPanel();
        ClocksChanged();

        if (kind == ClockKind.Alarm && (isNew || before != after))
            ShowToast(ClockTitle(clock), AlarmArmedText(clock));
    }

    private void CloseClockPanel()
    {
        _clockEditing = null;
        HideOverlay();
    }
}
