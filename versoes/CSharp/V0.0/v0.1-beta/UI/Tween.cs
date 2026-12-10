using Avalonia.Threading;

namespace NanoLeaf;

/// <summary>Uma animação em andamento. Cancel() para onde está; Complete() pula para o final.</summary>
internal sealed class TweenHandle
{
    private readonly DispatcherTimer _timer;
    private readonly Action<double> _frame;
    private readonly Action? _done;
    private readonly DateTime _start = DateTime.UtcNow;
    private readonly double _durationMs;
    private bool _finished;

    public TweenHandle(int durationMs, Action<double> frame, Action? done)
    {
        // Animações desligadas (Configurações > Geral): termina no próximo quadro. A ordem das chamadas continua a
        // mesma de uma animação normal (frame(0) agora, frame(1) e done depois), então nada mais precisa mudar.
        _durationMs = Tween.Instant ? 1 : Math.Max(1, durationMs);
        _frame = frame;
        _done = done;

        _timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16),
        };
        _timer.Tick += (_, _) => Step();

        _frame(0);
        _timer.Start();
    }

    private void Step()
    {
        if (_finished) return;

        var t = Math.Clamp((DateTime.UtcNow - _start).TotalMilliseconds / _durationMs, 0, 1);
        _frame(t);

        if (t >= 1)
        {
            _finished = true;
            _timer.Stop();
            _done?.Invoke();
        }
    }

    public void Cancel()
    {
        if (_finished) return;

        _finished = true;
        _timer.Stop();
    }

    public void Complete()
    {
        if (_finished) return;

        _finished = true;
        _timer.Stop();
        _frame(1);
        _done?.Invoke();
    }
}

internal static class Tween
{
    /// <summary>Animações desligadas ("Desligar todas as animações e transições", do perfil em uso).</summary>
    public static bool Instant { get; set; }

    /// <summary>Roda frame(t) com t de 0 a 1 ao longo de durationMs e depois chama done.</summary>
    public static TweenHandle Run(int durationMs, Action<double> frame, Action? done = null) =>
        new(durationMs, frame, done);

    public static double Lerp(double a, double b, double t) => a + (b - a) * t;

    public static double In(double t) => t * t * t;

    public static double Out(double t) => 1 - Math.Pow(1 - t, 3);

    public static double InOut(double t) =>
        t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
}
