using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace NanoLeaf;

/// <summary>
/// Cartão Misto: uma página de blocos (texto, tarefa, calendário, tabela).
/// Digitar "/" no começo de um bloco de texto abre um menu estilo Notion, filtrado pelo que vem depois da barra.
/// </summary>
internal sealed class MixedView : Grid
{
    private sealed record Command(string Title, string Hint, BlockKind Kind);

    private static readonly Command[] Commands =
    {
        new("Texto", "Escreva texto simples", BlockKind.Text),
        new("Tarefa", "Item de lista com checkbox", BlockKind.Task),
        new("Calendário", "Calendário mensal com checkboxes", BlockKind.Calendar),
        new("Tabela", "Planilha estilo Excel", BlockKind.Table),
    };

    private readonly List<Block> _blocks;
    private readonly StackPanel _stack = new() { Spacing = 8, Margin = new Thickness(0, 0, 12, 40) };
    private readonly List<TextBox?> _boxes = new();

    private readonly Border _menu;
    private readonly StackPanel _menuItems = new() { Spacing = 2 };
    private List<Command> _filtered = new();
    private int _menuSelected;
    private int _menuBlock = -1;

    public MixedView(List<Block> blocks)
    {
        _blocks = blocks;
        if (_blocks.Count == 0)
            _blocks.Add(new Block(BlockKind.Text));

        Children.Add(new ScrollViewer
        {
            Content = _stack,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        });

        var menuContent = new StackPanel { Spacing = 4 };
        menuContent.Children.Add(new TextBlock
        {
            Text = "Blocos",
            FontSize = 11,
            Foreground = Brush.Parse("#9AA29E"),
            Margin = new Thickness(10, 6, 0, 2),
        });
        menuContent.Children.Add(_menuItems);

        _menu = new Border
        {
            IsVisible = false,
            Width = 290,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Padding = new Thickness(6),
            CornerRadius = new CornerRadius(12),
            Background = Brush.Parse("#121715"),
            BorderBrush = Brush.Parse("#2A302D"),
            BorderThickness = new Thickness(1),
            Child = menuContent,
        };
        Children.Add(_menu); // por último, para ficar na frente da lista

        Rebuild(-1);
    }

    // ---------- Montagem dos blocos ----------

    private void Rebuild(int focus)
    {
        HideMenu();
        _stack.Children.Clear();
        _boxes.Clear();

        for (var i = 0; i < _blocks.Count; i++)
        {
            var block = _blocks[i];
            var index = i;
            TextBox? box = null;
            Control row;

            switch (block.Kind)
            {
                case BlockKind.Task:
                    row = BuildTaskRow(block, index, out var taskBox);
                    box = taskBox;
                    break;

                case BlockKind.Calendar:
                    block.Calendar ??= new CalendarData();
                    row = Wrap(new CalendarView(block.Calendar) { HorizontalAlignment = HorizontalAlignment.Left }, index);
                    break;

                case BlockKind.Table:
                    block.Table ??= new TableData();
                    row = Wrap(new TableView(block.Table) { Height = 340 }, index);
                    break;

                default:
                    row = BuildTextRow(block, index, out var textBox);
                    box = textBox;
                    break;
            }

            _boxes.Add(box);
            _stack.Children.Add(row);
        }

        FocusBlock(focus);
    }

    // Foca o bloco pedido; se ele não tiver campo de texto (calendário/tabela), usa o mais próximo.
    private void FocusBlock(int index)
    {
        if (index < 0 || _boxes.Count == 0) return;

        index = Math.Min(index, _boxes.Count - 1);

        TextBox? target = null;
        for (var i = index; i >= 0 && target is null; i--)
            target = _boxes[i];
        for (var i = index + 1; i < _boxes.Count && target is null; i++)
            target = _boxes[i];

        if (target is not null)
            Dispatcher.UIThread.Post(() => target.Focus());
    }

    private void EnsureTrailingText()
    {
        if (_blocks.Count == 0 || _blocks[^1].Kind is BlockKind.Calendar or BlockKind.Table)
            _blocks.Add(new Block(BlockKind.Text));
    }

    private Control BuildTextRow(Block block, int index, out TextBox box)
    {
        var tb = new TextBox
        {
            Text = block.Text,
            TextWrapping = TextWrapping.Wrap,
            Watermark = index == _blocks.Count - 1 ? "Escreva algo ou digite “/” para inserir um bloco…" : null,
        };
        tb.Classes.Add("plain");

        Ui.OnText(tb, text =>
        {
            block.Text = text;
            if (text.StartsWith('/')) ShowMenu(tb, index, text[1..]);
            else if (_menuBlock == index) HideMenu();
        });

        Ui.Hook(tb, e => OnTextKey(e, tb, index));

        box = tb;
        return tb;
    }

    private Control BuildTaskRow(Block block, int index, out TextBox box)
    {
        var check = new CheckBox
        {
            IsChecked = block.Done,
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(0),
            Margin = new Thickness(4, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };

        var tb = new TextBox
        {
            Text = block.Text,
            Opacity = block.Done ? 0.45 : 1,
            TextWrapping = TextWrapping.Wrap,
        };
        tb.Classes.Add("plain");

        Ui.OnText(tb, text => block.Text = text);
        check.IsCheckedChanged += (_, _) =>
        {
            block.Done = check.IsChecked == true;
            tb.Opacity = block.Done ? 0.45 : 1;
        };

        Ui.Hook(tb, e =>
        {
            if (e.Key == Key.Enter)
            {
                if (string.IsNullOrEmpty(tb.Text))
                {
                    block.Kind = BlockKind.Text; // Enter numa tarefa vazia encerra a lista
                    Rebuild(index);
                }
                else
                {
                    _blocks.Insert(index + 1, new Block(BlockKind.Task));
                    Rebuild(index + 1);
                }

                e.Handled = true;
            }
            else if (e.Key == Key.Back && string.IsNullOrEmpty(tb.Text))
            {
                block.Kind = BlockKind.Text; // Backspace numa tarefa vazia volta a ser texto
                Rebuild(index);
                e.Handled = true;
            }
        });

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        Grid.SetColumn(tb, 1);
        row.Children.Add(check);
        row.Children.Add(tb);

        box = tb;
        return row;
    }

    // Calendário e tabela ficam dentro de um contêiner com menu de botão direito.
    private Control Wrap(Control content, int index)
    {
        var delete = new MenuItem { Header = "Excluir bloco", Foreground = Brush.Parse("#E5736B") };
        delete.Click += (_, _) =>
        {
            _blocks.RemoveAt(index);
            EnsureTrailingText();
            Rebuild(Math.Max(0, index - 1));
        };

        var menu = new ContextMenu();
        menu.Items.Add(delete);

        return new Border
        {
            Child = content,
            Margin = new Thickness(0, 6),
            ContextMenu = menu,
        };
    }

    // ---------- Teclado nos blocos de texto ----------

    private void OnTextKey(KeyEventArgs e, TextBox tb, int index)
    {
        if (_menu.IsVisible && _menuBlock == index && _filtered.Count > 0)
        {
            switch (e.Key)
            {
                case Key.Down:
                    _menuSelected = (_menuSelected + 1) % _filtered.Count;
                    RenderMenu();
                    e.Handled = true;
                    return;

                case Key.Up:
                    _menuSelected = (_menuSelected - 1 + _filtered.Count) % _filtered.Count;
                    RenderMenu();
                    e.Handled = true;
                    return;

                case Key.Enter:
                case Key.Tab:
                    Apply(_filtered[_menuSelected].Kind, index);
                    e.Handled = true;
                    return;

                case Key.Escape:
                    HideMenu();
                    e.Handled = true;
                    return;
            }
        }

        switch (e.Key)
        {
            case Key.Enter:
                _blocks.Insert(index + 1, new Block(BlockKind.Text));
                Rebuild(index + 1);
                e.Handled = true;
                break;

            case Key.Back when string.IsNullOrEmpty(tb.Text) && _blocks.Count > 1:
                _blocks.RemoveAt(index);
                EnsureTrailingText();
                Rebuild(Math.Max(0, index - 1));
                e.Handled = true;
                break;
        }
    }

    // ---------- Menu "/" ----------

    private static bool Matches(string title, string query) =>
        CultureInfo.CurrentCulture.CompareInfo.IndexOf(
            title, query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    private void ShowMenu(TextBox tb, int index, string query)
    {
        _filtered = Commands.Where(c => Matches(c.Title, query)).ToList();
        if (_filtered.Count == 0)
        {
            HideMenu();
            return;
        }

        _menuBlock = index;
        _menuSelected = 0;
        RenderMenu();

        var point = tb.TranslatePoint(new Point(0, tb.Bounds.Height), this) ?? new Point(0, 0);
        _menu.Margin = new Thickness(point.X + 6, point.Y + 4, 0, 0);
        _menu.IsVisible = true;
    }

    private void HideMenu()
    {
        _menu.IsVisible = false;
        _menuBlock = -1;
    }

    private void RenderMenu()
    {
        _menuItems.Children.Clear();

        for (var i = 0; i < _filtered.Count; i++)
        {
            var command = _filtered[i];

            var content = new StackPanel { Spacing = 1 };
            content.Children.Add(new TextBlock
            {
                Text = command.Title,
                FontSize = 13,
                FontWeight = FontWeight.SemiBold,
            });
            content.Children.Add(new TextBlock
            {
                Text = command.Hint,
                FontSize = 11,
                Foreground = Brush.Parse("#9AA29E"),
            });

            // Focusable = false: clicar no item não tira o foco do campo de texto.
            var item = new Button { Content = content, Focusable = false };
            item.Classes.Add("menuitem");
            if (i == _menuSelected) item.Classes.Add("selected");

            var block = _menuBlock;
            item.Click += (_, _) => Apply(command.Kind, block);

            _menuItems.Children.Add(item);
        }
    }

    // Troca o bloco "/…" pelo bloco escolhido.
    private void Apply(BlockKind kind, int index)
    {
        if (index < 0 || index >= _blocks.Count) return;

        var replacement = new Block(kind);
        if (kind == BlockKind.Calendar) replacement.Calendar = new CalendarData();
        if (kind == BlockKind.Table) replacement.Table = new TableData();

        _blocks[index] = replacement;
        EnsureTrailingText();

        var focus = kind is BlockKind.Calendar or BlockKind.Table ? index + 1 : index;
        Rebuild(focus);
    }
}
