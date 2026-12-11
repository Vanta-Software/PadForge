using PadForge.Core.Model;

namespace PadForge.Core.Engine;

/// <summary>
/// Turns relative mouse motion into a stick deflection: the faster the mouse, the larger
/// the deflection. When no motion arrives for <see cref="MouseStickSettings.ReleaseDelayMs"/>,
/// the stick snaps back to neutral. Pure and time-driven so it can be unit tested.
/// </summary>
public sealed class MouseStickProcessor
{
    /// <summary>Mouse speed (counts per ms) giving full deflection at sensitivity 1.0.</summary>
    public const double FullScaleSpeed = 10.0;

    private MouseStickSettings _settings = new();
    private long _accX, _accY;
    private TimeSpan? _lastMove;
    private TimeSpan? _lastSample;
    private TimeSpan? _lastUpdate;

    public double X { get; private set; }
    public double Y { get; private set; }

    public void Configure(MouseStickSettings settings)
    {
        _settings = settings.Clone();
        Reset();
    }

    public void Reset()
    {
        _accX = _accY = 0;
        _lastMove = null;
        _lastSample = null;
        X = Y = 0;
    }

    public void AddMovement(int dx, int dy, TimeSpan now)
    {
        if (dx == 0 && dy == 0) return;
        _accX += dx;
        _accY += dy;
        _lastMove = now;
    }

    public (double X, double Y) Update(TimeSpan now)
    {
        var previousUpdate = _lastUpdate;
        _lastUpdate = now;

        if (_lastMove is null || (now - _lastMove.Value).TotalMilliseconds > Math.Max(1, _settings.ReleaseDelayMs))
        {
            Reset();
            return (0, 0);
        }

        if (_accX == 0 && _accY == 0)
            return (X, Y); // between two mouse reports: hold the current value

        var since = _lastSample ?? previousUpdate ?? now - TimeSpan.FromMilliseconds(1);
        var dt = Math.Clamp((now - since).TotalMilliseconds, 1.0, 50.0);
        _lastSample = now;

        double vx = _accX / dt, vy = _accY / dt;
        _accX = _accY = 0;

        var scale = Math.Max(0, _settings.Sensitivity) / FullScaleSpeed;
        var tx = vx * scale;
        var ty = -vy * scale; // mouse "down" is +Y on screen, stick "down" is -Y
        if (_settings.InvertY) ty = -ty;

        var magnitude = Math.Sqrt(tx * tx + ty * ty);
        if (magnitude > 0)
        {
            var antiDeadzone = Math.Clamp(_settings.AntiDeadzone, 0, 0.9);
            var shaped = antiDeadzone + (1 - antiDeadzone) * Math.Min(1.0, magnitude);
            tx = tx / magnitude * shaped;
            ty = ty / magnitude * shaped;
        }

        var smoothing = Math.Clamp(_settings.Smoothing, 0, 0.95);
        X = Math.Clamp(X * smoothing + tx * (1 - smoothing), -1, 1);
        Y = Math.Clamp(Y * smoothing + ty * (1 - smoothing), -1, 1);
        return (X, Y);
    }
}
