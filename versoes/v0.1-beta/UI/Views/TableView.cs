using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace NanoLeaf;

/// <summary>
/// Tabela estilo planilha: cabeçalhos A, B, C… e 1, 2, 3…, células editáveis,
/// botões para acrescentar linhas/colunas e navegação com ↑ ↓ Enter.
/// </summary>
internal sealed class TableView : Grid
{
    private readonly TableData _data;
    private readonly Grid _sheet = new()
    {
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Top,
    };
    private TextBox[,] _boxes = new TextBox[0, 0];

    public TableView(TableData data)
    {
        _data = data;
        RowDefinitions = new RowDefinitions("Auto,*");

        var addRow = new Button { Content = "+ Linha" };
        addRow.Classes.Add("capsule");
        addRow.Click += (_, _) =>
        {
            _data.Rows++;
            Build();
        };

        var addCol = new Button { Content = "+ Coluna" };
        addCol.Classes.Add("capsule");
        addCol.Click += (_, _) =>
        {
            _data.Cols++;
            Build();
        };

        var hint = new TextBlock
        {
            Text = "↑ ↓ e Enter navegam entre as células",
            FontSize = 11,
            Foreground = Brush.Parse("#9AA29E"),
            VerticalAlignment = VerticalAlignment.Center,
        };

        var bar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 0, 0, 10),
        };
        bar.Children.Add(addRow);
        bar.Children.Add(addCol);
        bar.Children.Add(hint);

        var scroll = new ScrollViewer
        {
            Content = _sheet,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        var frame = new Border
        {
            Child = scroll,
            CornerRadius = new CornerRadius(10),
            ClipToBounds = true,
            BorderBrush = Brush.Parse("#232927"),
            BorderThickness = new Thickness(1),
            Background = Brush.Parse("#0F1311"),
        };
        SetRow(frame, 1);

        Children.Add(bar);
        Children.Add(frame);

        Build();
    }

    private void Build()
    {
        _sheet.Children.Clear();
        _sheet.RowDefinitions.Clear();
        _sheet.ColumnDefinitions.Clear();

        _sheet.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(46)));
        for (var c = 0; c < _data.Cols; c++)
            _sheet.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(120)));

        _sheet.RowDefinitions.Add(new RowDefinition(new GridLength(30)));
        for (var r = 0; r < _data.Rows; r++)
            _sheet.RowDefinitions.Add(new RowDefinition(new GridLength(34)));

        _sheet.Children.Add(HeaderCell(string.Empty, 0, 0));
        for (var c = 0; c < _data.Cols; c++)
            _sheet.Children.Add(HeaderCell(ColumnName(c), 0, c + 1));
        for (var r = 0; r < _data.Rows; r++)
            _sheet.Children.Add(HeaderCell((r + 1).ToString(), r + 1, 0));

        _boxes = new TextBox[_data.Rows, _data.Cols];

        for (var r = 0; r < _data.Rows; r++)
        {
            for (var c = 0; c < _data.Cols; c++)
            {
                var row = r;
                var col = c;

                var cell = new Border
                {
                    BorderBrush = Brush.Parse("#232927"),
                    BorderThickness = new Thickness(0, 0, 1, 1),
                };
                Grid.SetRow(cell, r + 1);
                Grid.SetColumn(cell, c + 1);

                var box = new TextBox
                {
                    Text = _data.Cells.TryGetValue((r, c), out var value) ? value : string.Empty,
                    Padding = new Thickness(8, 0),
                    VerticalContentAlignment = VerticalAlignment.Center,
                    FontSize = 13,
                };
                box.Classes.Add("plain");

                Ui.OnText(box, text =>
                {
                    if (string.IsNullOrEmpty(text)) _data.Cells.Remove((row, col));
                    else _data.Cells[(row, col)] = text;
                });

                box.GotFocus += (_, _) => cell.Background = Brush.Parse("#241F1B");
                box.LostFocus += (_, _) => cell.Background = Brushes.Transparent;

                Ui.Hook(box, e =>
                {
                    switch (e.Key)
                    {
                        case Key.Enter:
                        case Key.Down:
                            FocusCell(row + 1, col);
                            e.Handled = true;
                            break;

                        case Key.Up:
                            FocusCell(row - 1, col);
                            e.Handled = true;
                            break;
                    }
                });

                cell.Child = box;
                _boxes[r, c] = box;
                _sheet.Children.Add(cell);
            }
        }
    }

    private void FocusCell(int row, int col)
    {
        if (row < 0 || row >= _data.Rows || col < 0 || col >= _data.Cols) return;

        _boxes[row, col].Focus();
    }

    private static Control HeaderCell(string text, int row, int col)
    {
        var cell = new Border
        {
            Background = Brush.Parse("#161B19"),
            BorderBrush = Brush.Parse("#2A302D"),
            BorderThickness = new Thickness(0, 0, 1, 1),
            Child = new TextBlock
            {
                Text = text,
                FontSize = 12,
                FontWeight = FontWeight.SemiBold,
                Foreground = Brush.Parse("#9AA29E"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        Grid.SetRow(cell, row);
        Grid.SetColumn(cell, col);
        return cell;
    }

    // 0 → A, 25 → Z, 26 → AA…
    private static string ColumnName(int index)
    {
        var name = string.Empty;
        var n = index + 1;
        while (n > 0)
        {
            n--;
            name = (char)('A' + n % 26) + name;
            n /= 26;
        }

        return name;
    }
}
