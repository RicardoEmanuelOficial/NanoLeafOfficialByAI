using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace NanoLeaf;

/// <summary>
/// Campo numérico compacto: "−  25  +". Clique nos botões, digite o número, use ↑ ↓ ou a roda do mouse.
/// Substitui o NumericUpDown (que ocupa muito espaço com as duas setas grandes) nos painéis compactos.
/// Usado no XAML como &lt;v:Stepper Minimum="1" Maximum="60" Step="5" /&gt;; o valor é definido pelo código.
/// </summary>
public sealed class Stepper : Border
{
    private readonly TextBox _box;
    private int _value;
    private bool _busy;

    public int Minimum { get; set; }
    public int Maximum { get; set; } = 99;
    public int Step { get; set; } = 1;

    /// <summary>Mostra sempre dois dígitos ("07"), para horas e minutos.</summary>
    public bool TwoDigits { get; set; }

    public event Action<int>? ValueChanged;

    public int Value
    {
        get
        {
            Commit(); // um número digitado e ainda não confirmado também conta
            return _value;
        }
        set
        {
            _value = Math.Clamp(value, Minimum, Maximum);
            Show();
        }
    }

    public Stepper()
    {
        Height = 32;
        MinWidth = 88;
        CornerRadius = new CornerRadius(10);
        Background = Brush.Parse("#0E1311");
        BorderBrush = Brush.Parse("#2A302D");
        BorderThickness = new Thickness(1);
        ClipToBounds = true;

        var minus = MakeButton("−", "Diminuir (↓ ou roda do mouse)");
        var plus = MakeButton("+", "Aumentar (↑ ou roda do mouse)");

        _box = new TextBox
        {
            MaxLength = 3,
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(0),
            MinWidth = 0,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        _box.Classes.Add("plain");

        minus.Click += (_, _) => Nudge(-Step);
        plus.Click += (_, _) => Nudge(+Step);

        Ui.Hook(_box, e =>
        {
            switch (e.Key)
            {
                case Key.Up:
                    e.Handled = true;
                    Nudge(+Step);
                    break;
                case Key.Down:
                    e.Handled = true;
                    Nudge(-Step);
                    break;
                case Key.Enter:
                    Commit(); // sem marcar como tratado: o painel ainda pode usar o Enter (salvar)
                    break;
            }
        });

        _box.GotFocus += (_, _) => BorderBrush = Brush.Parse("#5A4A3C");
        _box.LostFocus += (_, _) =>
        {
            BorderBrush = Brush.Parse("#2A302D");
            Commit();
        };

        PointerWheelChanged += (_, e) =>
        {
            if (e.Delta.Y == 0) return;
            e.Handled = true;
            Nudge(e.Delta.Y > 0 ? +Step : -Step);
        };

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        Grid.SetColumn(_box, 1);
        Grid.SetColumn(plus, 2);
        grid.Children.Add(minus);
        grid.Children.Add(_box);
        grid.Children.Add(plus);
        Child = grid;

        Show();
    }

    private static Button MakeButton(string text, string tip)
    {
        var button = new Button
        {
            Content = text,
            VerticalAlignment = VerticalAlignment.Stretch,
            Focusable = false, // o foco fica no número; Tab pula os botões
        };
        button.Classes.Add("stepbtn");
        ToolTip.SetTip(button, tip);
        return button;
    }

    private void Nudge(int delta)
    {
        Commit();

        // Passos maiores que 1 caem em múltiplos do passo (ex.: 23 + 5 → 25, não 28).
        var next = delta > 0
            ? (_value / Step + 1) * Step
            : _value % Step == 0 ? _value - Step : _value / Step * Step;

        Set(Math.Clamp(next, Minimum, Maximum));
    }

    private void Commit()
    {
        if (_busy) return;

        var digits = new string((_box.Text ?? string.Empty).Where(char.IsDigit).ToArray());
        if (digits.Length == 0 || !int.TryParse(digits, out var typed))
        {
            Show(); // apagou ou digitou algo inválido: volta o número anterior
            return;
        }

        Set(Math.Clamp(typed, Minimum, Maximum));
    }

    private void Set(int value)
    {
        var changed = value != _value;
        _value = value;
        Show();
        if (changed) ValueChanged?.Invoke(value);
    }

    private void Show()
    {
        var text = TwoDigits ? _value.ToString("00") : _value.ToString();
        if (_box.Text == text) return;

        _busy = true;
        _box.Text = text;
        _busy = false;
    }
}
