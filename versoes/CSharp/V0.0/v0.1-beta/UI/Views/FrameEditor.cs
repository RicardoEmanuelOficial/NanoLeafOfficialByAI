using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace NanoLeaf;

/// <summary>
/// Janela de ajuste de uma imagem: arrastar move a imagem, a roda do mouse ou a barra dão zoom.
/// Usada no editor de cartão (retangular) e no perfil (redonda). Mexe só no ImageFrame recebido.
/// </summary>
internal sealed class FrameEditor : StackPanel
{
    private readonly Border _view;
    private readonly Slider _zoom;
    private readonly double _aspect;
    private Bitmap? _image;
    private ImageFrame _frame = new();
    private Point? _last;
    private bool _updating;

    /// <summary>Disparado a cada ajuste feito pelo usuário (para atualizar as miniaturas).</summary>
    public event Action? Changed;

    public FrameEditor(double width, double height, bool circle)
    {
        _aspect = width / height;
        Spacing = 8;

        _view = new Border
        {
            Width = width,
            Height = height,
            HorizontalAlignment = HorizontalAlignment.Left,
            CornerRadius = circle ? new CornerRadius(Math.Min(width, height) / 2) : new CornerRadius(12),
            ClipToBounds = true,
            BorderBrush = Brush.Parse("#2A302D"),
            BorderThickness = new Thickness(1),
            Background = Brush.Parse("#0D1110"),
            Cursor = new Cursor(StandardCursorType.SizeAll),
        };

        _view.PointerPressed += (_, e) =>
        {
            if (_image is null || !e.GetCurrentPoint(_view).Properties.IsLeftButtonPressed) return;

            _last = e.GetPosition(_view);
            e.Pointer.Capture(_view);
            e.Handled = true;
        };

        _view.PointerMoved += (_, e) =>
        {
            if (_image is null || _last is not { } last) return;

            var position = e.GetPosition(_view);
            var (w, h) = ImageFraming.Visible(_image, _frame, _aspect);

            // Arrastar a imagem para a direita faz o centro da parte visível andar para a esquerda.
            _frame.X -= (position.X - last.X) / width * w;
            _frame.Y -= (position.Y - last.Y) / height * h;
            _last = position;

            Apply();
        };

        _view.PointerReleased += (_, e) =>
        {
            _last = null;
            e.Pointer.Capture(null);
        };

        _view.PointerCaptureLost += (_, _) => _last = null;

        _view.PointerWheelChanged += (_, e) =>
        {
            if (_image is null) return;

            _frame.Zoom = Math.Clamp(_frame.Zoom + e.Delta.Y * 0.15, 1, ImageFrame.MaxZoom);
            SyncSlider();
            Apply();
            e.Handled = true;
        };

        _zoom = new Slider
        {
            Minimum = 1,
            Maximum = ImageFrame.MaxZoom,
            SmallChange = 0.05,
            LargeChange = 0.25,
            Width = Math.Max(160, width),
            HorizontalAlignment = HorizontalAlignment.Left,
        };

        _zoom.PropertyChanged += (_, e) =>
        {
            if (_updating || e.Property != RangeBase.ValueProperty || _image is null) return;

            _frame.Zoom = _zoom.Value;
            Apply();
        };

        var hint = new TextBlock
        {
            Text = "Arraste a imagem para movê-la · zoom pela barra ou pela roda do mouse",
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = Math.Max(240, width),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        hint.Classes.Add("muted");

        Children.Add(_view);
        Children.Add(_zoom);
        Children.Add(hint);
    }

    /// <summary>Mostra a imagem com o enquadramento (que será alterado diretamente). Sem imagem, o editor some.</summary>
    public void Show(Bitmap? image, ImageFrame frame)
    {
        _image = image;
        _frame = frame;
        _last = null;
        IsVisible = image is not null;

        SyncSlider();
        Render();
    }

    private void SyncSlider()
    {
        _updating = true;
        _zoom.Value = _frame.Zoom;
        _updating = false;
    }

    private void Apply()
    {
        Render();
        Changed?.Invoke();
    }

    private void Render()
    {
        if (_image is null)
        {
            _view.Background = Brush.Parse("#0D1110");
            return;
        }

        ImageFraming.Normalize(_image, _frame, _aspect);
        _view.Background = ImageFraming.Brush(_image, _frame, _aspect);
    }
}
