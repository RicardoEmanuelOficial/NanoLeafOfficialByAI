using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace NanoLeaf;

/// <summary>
/// Calendário mensal. Cada dia tem um checkbox e pode ter um lembrete (clique no dia).
/// O checkbox é o "feito" do lembrete: marcado, o lembrete aparece riscado e não avisa mais.
/// O clima aparece na mesma linha (e no mesmo tamanho) do nome do mês.
/// Cada cartão tem o seu próprio CalendarData, então os calendários não se misturam.
/// </summary>
internal sealed class CalendarView : Border
{
    private static readonly CultureInfo Pt = new("pt-BR");
    private static readonly string[] WeekDays = { "dom", "seg", "ter", "qua", "qui", "sex", "sáb" };

    private readonly CalendarData _data;
    private readonly bool _fill;

    private readonly TextBlock _title = new()
    {
        FontSize = 16,
        FontWeight = FontWeight.SemiBold,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private readonly TextBlock _weather = new()
    {
        FontSize = 16,
        FontWeight = FontWeight.SemiBold,
        Foreground = Brush.Parse("#B5BAB6"),
        VerticalAlignment = VerticalAlignment.Center,
        IsVisible = false,
    };

    private readonly UniformGrid _days = new() { Columns = 7 };

    /// <param name="fill">
    /// true: ocupa todo o espaço que receber (cartão de Tarefas): os dias crescem na largura e na altura.
    /// false: tamanho fixo (bloco de calendário dentro do Misto).
    /// </param>
    public CalendarView(CalendarData data, bool fill = false)
    {
        _data = data;
        _fill = fill;

        if (!fill) Width = 500;
        Padding = new Thickness(20);
        CornerRadius = new CornerRadius(16);
        Background = Brush.Parse("#121715");
        BorderBrush = Brush.Parse("#232927");
        BorderThickness = new Thickness(1);

        var prev = NavButton(left: true);
        prev.Click += (_, _) =>
        {
            _data.Month = _data.Month.AddMonths(-1);
            Render();
        };

        var next = NavButton(left: false);
        next.Click += (_, _) =>
        {
            _data.Month = _data.Month.AddMonths(1);
            Render();
        };

        // Mês e clima na mesma linha, centralizados entre as duas setas.
        var titleRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        titleRow.Children.Add(_title);
        titleRow.Children.Add(_weather);

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        Grid.SetColumn(titleRow, 1);
        Grid.SetColumn(next, 2);
        header.Children.Add(prev);
        header.Children.Add(titleRow);
        header.Children.Add(next);

        var weekHeader = new UniformGrid { Columns = 7 };
        foreach (var name in WeekDays)
        {
            weekHeader.Children.Add(new TextBlock
            {
                Text = name,
                FontSize = 11,
                Foreground = Brush.Parse("#9AA29E"),
                HorizontalAlignment = HorizontalAlignment.Center,
            });
        }

        // Grade com a última linha "*": quando o calendário recebe mais altura (cartão de Tarefas em tela cheia),
        // a sobra vai para os dias em vez de ficar vazia embaixo.
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*") };
        weekHeader.Margin = new Thickness(0, 14, 0, 0);
        _days.Margin = new Thickness(0, 10, 0, 0);
        Grid.SetRow(weekHeader, 1);
        Grid.SetRow(_days, 2);
        root.Children.Add(header);
        root.Children.Add(weekHeader);
        root.Children.Add(_days);
        Child = root;

        // Só escuta o clima enquanto o calendário está na tela.
        AttachedToVisualTree += (_, _) =>
        {
            WeatherService.Changed += ShowWeather;
            ShowWeather();
        };
        DetachedFromVisualTree += (_, _) => WeatherService.Changed -= ShowWeather;

        Render();
    }

    private void ShowWeather()
    {
        var text = WeatherService.Text;
        _weather.Text = text ?? string.Empty;
        _weather.IsVisible = !string.IsNullOrEmpty(text);
    }

    // Botão redondo com seta grande, para trocar de mês.
    private static Button NavButton(bool left)
    {
        var button = new Button
        {
            Content = Ui.Chevron(left, 24, 3.2, "#E8E6E1"),
            Width = 52,
            Height = 52,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(26),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        button.Classes.Add("pill");
        return button;
    }

    private void Render()
    {
        var month = _data.Month;
        var title = month.ToString("MMMM 'de' yyyy", Pt);
        _title.Text = char.ToUpper(title[0], Pt) + title[1..];

        var offset = (int)new DateOnly(month.Year, month.Month, 1).DayOfWeek; // domingo = 0
        var daysInMonth = DateTime.DaysInMonth(month.Year, month.Month);
        var weeks = (offset + daysInMonth + 6) / 7;
        var today = DateOnly.FromDateTime(DateTime.Today);

        _days.Children.Clear();
        _days.Rows = weeks;

        for (var i = 0; i < weeks * 7; i++)
        {
            var dayNumber = i - offset + 1;
            if (dayNumber < 1 || dayNumber > daysInMonth)
            {
                _days.Children.Add(new Border());
                continue;
            }

            _days.Children.Add(BuildCell(new DateOnly(month.Year, month.Month, dayNumber), today));
        }
    }

    private Control BuildCell(DateOnly date, DateOnly today)
    {
        var isToday = date == today;
        var marked = _data.Days.Contains(date);
        _data.Reminders.TryGetValue(date, out var reminder);
        var hasReminder = !string.IsNullOrWhiteSpace(reminder);
        var overdue = hasReminder && !marked && date < today;

        var cell = new Border
        {
            Margin = new Thickness(3),
            MinHeight = 72,
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            BorderBrush = Brush.Parse(isToday ? "#E8B993" : "#232927"),
            Background = Brush.Parse(marked ? "#2A2420" : "#161B19"),
        };
        ToolTip.SetTip(cell, hasReminder ? reminder : "Clique para adicionar um lembrete");

        var content = new Grid { ClipToBounds = true }; // um lembrete longo não passa por cima do checkbox vizinho

        // Área clicável do dia (o checkbox, por cima, tem o seu próprio clique).
        var hit = new Border
        {
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        hit.Tapped += (_, _) => EditReminder(date, cell);
        content.Children.Add(hit);

        content.Children.Add(new TextBlock
        {
            Text = date.Day.ToString(),
            FontSize = 12,
            FontWeight = isToday ? FontWeight.Bold : FontWeight.Normal,
            Foreground = Brush.Parse(isToday ? "#E8B993" : "#B5BAB6"),
            Margin = new Thickness(9, 6, 0, 0),
            IsHitTestVisible = false,
        });

        if (hasReminder)
        {
            content.Children.Add(new TextBlock
            {
                Text = reminder,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                MaxLines = _fill ? 4 : 2, // dias maiores mostram mais do lembrete
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = Brush.Parse(overdue ? "#E5736B" : "#E8E6E1"),
                TextDecorations = marked ? TextDecorations.Strikethrough : null,
                Opacity = marked ? 0.5 : 1,
                Margin = new Thickness(9, 26, 9, 28),
                VerticalAlignment = VerticalAlignment.Top,
                IsHitTestVisible = false,
            });

            // Bolinha de lembrete: pêssego = pendente, vermelha = atrasado, cinza = feito.
            content.Children.Add(new Border
            {
                Width = 7,
                Height = 7,
                CornerRadius = new CornerRadius(4),
                Background = Brush.Parse(marked ? "#5A605C" : overdue ? "#E5736B" : "#E8B993"),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 10, 10, 0),
                IsHitTestVisible = false,
            });
        }

        var check = new CheckBox
        {
            IsChecked = marked,
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 8, 6),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        check.IsCheckedChanged += (_, _) =>
        {
            if (check.IsChecked == true) _data.Days.Add(date);
            else _data.Days.Remove(date);

            // Redesenha depois do clique para atualizar o risco no lembrete.
            Dispatcher.UIThread.Post(Render);
        };
        content.Children.Add(check);

        cell.Child = content;
        return cell;
    }

    // Janelinha ao lado do dia para escrever, trocar ou remover o lembrete.
    private void EditReminder(DateOnly date, Control anchor)
    {
        _data.Reminders.TryGetValue(date, out var current);

        var dayName = date.ToString("dddd, d 'de' MMMM", Pt);
        var heading = new TextBlock
        {
            Text = char.ToUpper(dayName[0], Pt) + dayName[1..],
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
        };

        var box = new TextBox
        {
            Text = current ?? string.Empty,
            Watermark = "Escreva o lembrete…",
            MaxLength = 80,
            Width = 280,
        };

        var hint = new TextBlock
        {
            Text = "Marque o checkbox do dia quando o lembrete for cumprido.",
            FontSize = 11,
            Foreground = Brush.Parse("#9AA29E"),
            TextWrapping = TextWrapping.Wrap,
            Width = 280,
        };

        var flyout = new Flyout { Placement = PlacementMode.Bottom };

        var save = new Button { Content = "Salvar" };
        save.Classes.Add("primary");
        save.Classes.Add("action");

        var remove = new Button { Content = "Remover", IsEnabled = !string.IsNullOrEmpty(current) };
        remove.Classes.Add("pill");
        remove.Classes.Add("action");

        void Commit()
        {
            var text = box.Text?.Trim();
            if (string.IsNullOrEmpty(text)) _data.Reminders.Remove(date);
            else _data.Reminders[date] = text;

            flyout.Hide();
            Render();
        }

        save.Click += (_, _) => Commit();
        remove.Click += (_, _) =>
        {
            _data.Reminders.Remove(date);
            flyout.Hide();
            Render();
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;

            Commit();
            e.Handled = true;
        };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        buttons.Children.Add(remove);
        buttons.Children.Add(save);

        var panel = new StackPanel { Spacing = 12, Margin = new Thickness(4) };
        panel.Children.Add(heading);
        panel.Children.Add(box);
        panel.Children.Add(hint);
        panel.Children.Add(buttons);

        flyout.Content = panel;
        flyout.ShowAt(anchor);

        Dispatcher.UIThread.Post(() => box.Focus());
    }
}
