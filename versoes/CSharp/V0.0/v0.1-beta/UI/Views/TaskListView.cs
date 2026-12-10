using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;

namespace NanoLeaf;

/// <summary>
/// Lista de tarefas: uma linha com checkbox e texto por item.
/// Enter cria a próxima linha, Backspace numa linha vazia apaga, setas sobem e descem.
/// </summary>
internal sealed class TaskListView : StackPanel
{
    private readonly List<TaskItem> _items;
    private readonly List<TextBox> _boxes = new();

    public TaskListView(List<TaskItem> items)
    {
        _items = items;
        Spacing = 2;

        // Cartão novo começa com algumas linhas em branco, como no modelo.
        if (_items.Count == 0)
        {
            for (var i = 0; i < 6; i++)
                _items.Add(new TaskItem());
        }

        Rebuild(-1);
    }

    private void Rebuild(int focus)
    {
        Children.Clear();
        _boxes.Clear();

        var firstEmpty = _items.FindIndex(t => string.IsNullOrEmpty(t.Text));

        for (var i = 0; i < _items.Count; i++)
        {
            var item = _items[i];
            var index = i;

            var check = new CheckBox
            {
                IsChecked = item.Done,
                MinWidth = 0,
                MinHeight = 0,
                Padding = new Thickness(0),
                Margin = new Thickness(4, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };

            var box = new TextBox
            {
                Text = item.Text,
                Opacity = item.Done ? 0.45 : 1,
                VerticalAlignment = VerticalAlignment.Center,
                // Dica só na primeira linha vazia, para a lista não parecer só uma coluna de checkboxes soltos.
                Watermark = i == firstEmpty ? "Escreva uma tarefa…" : null,
            };
            box.Classes.Add("plain");

            Ui.OnText(box, text => item.Text = text);
            check.IsCheckedChanged += (_, _) =>
            {
                item.Done = check.IsChecked == true;
                box.Opacity = item.Done ? 0.45 : 1;
            };

            Ui.Hook(box, e =>
            {
                switch (e.Key)
                {
                    case Key.Enter:
                        _items.Insert(index + 1, new TaskItem());
                        Rebuild(index + 1);
                        e.Handled = true;
                        break;

                    case Key.Back when string.IsNullOrEmpty(box.Text) && _items.Count > 1:
                        _items.RemoveAt(index);
                        Rebuild(Math.Max(0, index - 1));
                        e.Handled = true;
                        break;

                    case Key.Up when index > 0:
                        _boxes[index - 1].Focus();
                        e.Handled = true;
                        break;

                    case Key.Down when index < _boxes.Count - 1:
                        _boxes[index + 1].Focus();
                        e.Handled = true;
                        break;
                }
            });

            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), MinHeight = 38 };
            Grid.SetColumn(box, 1);
            row.Children.Add(check);
            row.Children.Add(box);

            Children.Add(row);
            _boxes.Add(box);
        }

        if (focus >= 0 && focus < _boxes.Count)
        {
            var target = _boxes[focus];
            Dispatcher.UIThread.Post(() => target.Focus());
        }
    }
}
