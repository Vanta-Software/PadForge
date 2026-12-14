namespace PadForge.Core.Model;

/// <summary>A pedal: which axis of the wheel, and what it reads released and fully pressed.</summary>
public sealed record PedalAxis(int Axis, short Rest = short.MaxValue, short Full = short.MinValue);

/// <summary>
/// How a steering wheel plays a controller: steering → left stick, accelerator → right trigger, brake → left trigger.
/// The defaults are those of a Logitech G920 / G29 as Windows reports it; calibration replaces them.
/// </summary>
public sealed record WheelSettings
{
    /// <summary>Lock-to-lock travel of the wheel itself.</summary>
    public const int WheelTravel = 900;
    public const int MinDegrees = 90;
    public const double MaxAntiDeadzone = 0.3;

    /// <summary>Degrees of wheel, lock to lock, that cover the whole stick.</summary>
    public int Degrees { get; init; } = 270;

    /// <summary>Stick deflection given as soon as the wheel turns, to get past the game's own dead zone.</summary>
    public double AntiDeadzone { get; init; } = 0.1;

    public int SteerAxis { get; init; }
    public bool SteerInverted { get; init; }
    public PedalAxis Gas { get; init; } = new(1);
    public PedalAxis Brake { get; init; } = new(2);

    public WheelSettings Normalize() => this with
    {
        Degrees = Math.Clamp(Degrees, MinDegrees, WheelTravel),
        AntiDeadzone = Math.Clamp(AntiDeadzone, 0, MaxAntiDeadzone),
        SteerAxis = Math.Max(0, SteerAxis),
        Gas = Gas ?? new(1),
        Brake = Brake ?? new(2),
    };

    public short Steer(IReadOnlyList<short> axes)
    {
        if (SteerAxis >= axes.Count) return 0;
        var x = axes[SteerAxis] / 32767.0 * ((double)WheelTravel / Degrees) * (SteerInverted ? -1 : 1);
        var size = Math.Min(1, Math.Abs(x));
        if (size < 0.004) return 0; // a wheel at rest is never exactly centred
        return (short)(Math.Sign(x) * (AntiDeadzone + (1 - AntiDeadzone) * size) * 32767);
    }

    public static byte Pedal(IReadOnlyList<short> axes, PedalAxis pedal)
    {
        if (pedal.Axis < 0 || pedal.Axis >= axes.Count || pedal.Full == pedal.Rest) return 0;
        var pressed = (double)(axes[pedal.Axis] - pedal.Rest) / (pedal.Full - pedal.Rest);
        // 3 % of slack at rest: a tired pedal must not hold the brake
        return (byte)(Math.Clamp((pressed - 0.03) / 0.97, 0, 1) * 255);
    }

    /// <summary>Calibration: the axis that moved most from its rest position, or -1 when none moved a quarter of its travel.</summary>
    public static int MovedAxis(IReadOnlyList<short> rest, IReadOnlyList<short> now)
    {
        var best = -1;
        var bestDelta = 16000;
        for (var i = 0; i < Math.Min(rest.Count, now.Count); i++)
        {
            var delta = Math.Abs(now[i] - rest[i]);
            if (delta > bestDelta) (best, bestDelta) = (i, delta);
        }
        return best;
    }
}
