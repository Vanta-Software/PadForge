using System.Globalization;
using System.Windows;
using System.Windows.Media;
using PadForge.Core.Model;

namespace PadForge.App.Controls;

/// <summary>Live drawing of a pad in the PadForge "black chrome" style: Xbox layout, or DualSense / DualShock layout.</summary>
public sealed class GamepadView : FrameworkElement
{
    public static readonly DependencyProperty StateProperty = DependencyProperty.Register(
        nameof(State), typeof(GamepadState), typeof(GamepadView),
        new FrameworkPropertyMetadata(default(GamepadState), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsLiveProperty = DependencyProperty.Register(
        nameof(IsLive), typeof(bool), typeof(GamepadView),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ColorCodeProperty = DependencyProperty.Register(
        nameof(ColorCode), typeof(string), typeof(GamepadView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LightColorProperty = DependencyProperty.Register(
        nameof(LightColor), typeof(string), typeof(GamepadView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>DualSense edition code: tints the body. Null keeps the black body.</summary>
    public string? ColorCode
    {
        get => (string?)GetValue(ColorCodeProperty);
        set => SetValue(ColorCodeProperty, value);
    }

    /// <summary>Light bar colour "#RRGGBB" (PlayStation layout).</summary>
    public string? LightColor
    {
        get => (string?)GetValue(LightColorProperty);
        set => SetValue(LightColorProperty, value);
    }

    public GamepadState State
    {
        get => (GamepadState)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    public bool IsLive
    {
        get => (bool)GetValue(IsLiveProperty);
        set => SetValue(IsLiveProperty, value);
    }

    public static readonly DependencyProperty FamilyProperty = DependencyProperty.Register(
        nameof(Family), typeof(PadFamily), typeof(GamepadView),
        new FrameworkPropertyMetadata(PadFamily.Xbox, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Labels printed on the drawing: Xbox (A B X Y), PlayStation (✕ ○ □ △) or Nintendo (B A Y X).</summary>
    public PadFamily Family
    {
        get => (PadFamily)GetValue(FamilyProperty);
        set => SetValue(FamilyProperty, value);
    }

    /// <summary>Face (south, east, west, north), shoulders, triggers.</summary>
    private static (string S, string E, string W, string N, string L1, string R1, string L2, string R2) Labels(PadFamily f) => f switch
    {
        PadFamily.PlayStation => ("✕", "○", "□", "△", "L1", "R1", "L2", "R2"),
        PadFamily.Nintendo => ("B", "A", "Y", "X", "L", "R", "ZL", "ZR"),
        _ => ("A", "B", "X", "Y", "LB", "RB", "LT", "RT"),
    };

    private static readonly Brush Lit = Frozen(Colors.White);
    private static readonly Brush Ink = Frozen(Color.FromRgb(0x08, 0x08, 0x08));
    private static readonly Brush Well = Frozen(Color.FromRgb(0x16, 0x16, 0x16));
    private static readonly Brush Soft = Frozen(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
    private static readonly Brush BodyFill = BodyGradient();
    private static readonly Brush Halo = HaloBrush();

    /// <summary>Diffuse white halo around a pressed element (drawn under it).</summary>
    private static void Glow(DrawingContext dc, Point c, double radius, double strength = 1)
    {
        if (strength <= 0.02) return;
        dc.PushOpacity(Math.Min(1, strength));
        dc.DrawEllipse(Halo, null, c, radius, radius);
        dc.Pop();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var w = double.IsInfinity(availableSize.Width) ? 520 : Math.Min(availableSize.Width, 560);
        w = Math.Min(w, availableSize.Height / 0.62); // shrink rather than be cut off when short of height
        return new Size(w, w * 0.62);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        if (w < 60) return;
        var u = w / 100.0;
        Point P(double x, double y) => new(x * u, y * u);

        dc.PushOpacity(IsLive ? 1.0 : 0.5);
        var s = State;
        var labels = Labels(Family);
        var outline = new Pen(Lit, Math.Max(1.5, 0.45 * u));
        var thin = new Pen(Soft, Math.Max(1, 0.25 * u));

        var playStation = Family == PadFamily.PlayStation;
        var edition = playStation ? DualSense.Edition(ColorCode) : null;

        // shoulders (bumpers) with the trigger value as a light bar above them
        DrawShoulder(dc, P(14, 5), P(36, 9.5), s.Buttons.HasFlag(PadButtons.LeftShoulder), s.LeftTrigger / 255.0, outline, u, left: true, labels.L1, labels.L2);
        DrawShoulder(dc, P(64, 5), P(86, 9.5), s.Buttons.HasFlag(PadButtons.RightShoulder), s.RightTrigger / 255.0, outline, u, left: false, labels.R1, labels.R2);

        // body
        var body = new StreamGeometry();
        using (var g = body.Open())
        {
            g.BeginFigure(P(24, 9), true, true);
            g.BezierTo(P(36, 7), P(64, 7), P(76, 9), true, true);
            g.BezierTo(P(92, 11), P(98, 30), P(99, 47), true, true);
            g.BezierTo(P(100, 58), P(92, 62), P(85, 56), true, true);
            g.BezierTo(P(79, 51), P(74, 44), P(67, 42), true, true);
            g.LineTo(P(33, 42), true, true);
            g.BezierTo(P(26, 44), P(21, 51), P(15, 56), true, true);
            g.BezierTo(P(8, 62), P(0, 58), P(1, 47), true, true);
            g.BezierTo(P(2, 30), P(8, 11), P(24, 9), true, true);
        }
        body.Freeze();
        dc.DrawGeometry(edition is null ? BodyFill : Frozen(Rgb(edition.Shell)), outline, body);
        if (playStation) DrawPlayStationCentre(dc, P, u, edition, thin);

        // sticks: symmetric on PlayStation pads, offset on the Xbox layout (d-pad and left stick swapped)
        var leftStick = playStation ? P(36, 36) : P(23, 23);
        var rightStick = playStation ? P(64, 36) : P(62, 37);
        DrawStick(dc, leftStick, 6.6 * u, s.LeftX, s.LeftY, s.Buttons.HasFlag(PadButtons.LeftThumb), outline, thin);
        DrawStick(dc, rightStick, 6.6 * u, s.RightX, s.RightY, s.Buttons.HasFlag(PadButtons.RightThumb), outline, thin);

        // d-pad
        DrawDPad(dc, playStation ? P(19, 23) : P(36, 37), 3.2 * u, 3.4 * u, s.Buttons, outline);

        // face buttons
        var fc = P(81, 22);
        var off = 5.4 * u;
        var r = 2.7 * u;
        DrawFace(dc, new Point(fc.X, fc.Y + off), r, s.Buttons.HasFlag(PadButtons.A), labels.S, outline);
        DrawFace(dc, new Point(fc.X + off, fc.Y), r, s.Buttons.HasFlag(PadButtons.B), labels.E, outline);
        DrawFace(dc, new Point(fc.X - off, fc.Y), r, s.Buttons.HasFlag(PadButtons.X), labels.W, outline);
        DrawFace(dc, new Point(fc.X, fc.Y - off), r, s.Buttons.HasFlag(PadButtons.Y), labels.N, outline);

        // centre buttons
        DrawSmall(dc, playStation ? P(29, 14) : P(43, 22), 2.0 * u, s.Buttons.HasFlag(PadButtons.Back), "⧉", thin);
        DrawSmall(dc, playStation ? P(71, 14) : P(57, 22), 2.0 * u, s.Buttons.HasFlag(PadButtons.Start), "≡", thin);
        DrawSmall(dc, playStation ? P(50, 34) : P(50, 14), 2.4 * u, s.Buttons.HasFlag(PadButtons.Guide), "", thin);

        dc.Pop();
    }

    /// <summary>Dark centre section, touchpad and light bar of a PlayStation pad.</summary>
    private void DrawPlayStationCentre(DrawingContext dc, Func<double, double, Point> p, double u, DualSenseEdition? edition, Pen thin)
    {
        if (edition is not null)
        {
            var centre = new StreamGeometry();
            using (var g = centre.Open())
            {
                g.BeginFigure(p(28, 28), true, true);
                g.BezierTo(p(36, 30), p(64, 30), p(72, 28), true, true);
                g.BezierTo(p(75, 34), p(74, 41), p(67, 41.5), true, true);
                g.LineTo(p(33, 41.5), true, true);
                g.BezierTo(p(26, 41), p(25, 34), p(28, 28), true, true);
            }
            centre.Freeze();
            dc.DrawGeometry(Frozen(Rgb(edition.Center)), null, centre);
        }

        var pad = new Rect(p(35, 10), p(65, 27));
        dc.DrawRoundedRectangle(Frozen(edition is null ? Color.FromRgb(0x16, 0x16, 0x16) : Rgb(edition.Center)), thin, pad, 2.5 * u, 2.5 * u);

        if (LightColors.Parse(LightColor) is not { } rgb) return;
        var light = Color.FromRgb(rgb.R, rgb.G, rgb.B);
        var glow = new Pen(new SolidColorBrush(Color.FromArgb(0x60, rgb.R, rgb.G, rgb.B)), 2.6 * u) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var line = new Pen(new SolidColorBrush(light), 0.9 * u) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        foreach (var x in new[] { 33.4, 66.6 })
        {
            dc.DrawLine(glow, p(x, 11.5), p(x, 25));
            dc.DrawLine(line, p(x, 11.5), p(x, 25));
        }
    }

    private static Color Rgb(int v) => Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);

    private void DrawShoulder(DrawingContext dc, Point a, Point b, bool pressed, double trigger, Pen pen, double u, bool left,
        string shoulderLabel, string triggerLabel)
    {
        var rect = new Rect(a, b);
        var mid = new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        if (pressed) Glow(dc, mid, rect.Width * 0.75);
        if (trigger > 0) Glow(dc, new Point(mid.X, rect.Y - 2.3 * u), rect.Width * 0.6, trigger * 0.8);
        dc.DrawRoundedRectangle(pressed ? Lit : Well, pen, rect, 2.2 * u, 2.2 * u);
        DrawLabel(dc, shoulderLabel, new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2), 2.4 * u, pressed ? Ink : Lit);

        // trigger bar
        var bar = new Rect(rect.X + 2 * u, rect.Y - 3 * u, rect.Width - 4 * u, 1.4 * u);
        dc.DrawRoundedRectangle(Well, new Pen(Soft, 1), bar, 0.7 * u, 0.7 * u);
        if (trigger > 0)
        {
            var fill = left
                ? new Rect(bar.X, bar.Y, bar.Width * trigger, bar.Height)
                : new Rect(bar.Right - bar.Width * trigger, bar.Y, bar.Width * trigger, bar.Height);
            dc.DrawRoundedRectangle(Lit, null, fill, 0.7 * u, 0.7 * u);
        }
        DrawLabel(dc, triggerLabel, new Point(left ? bar.X - 2.5 * u : bar.Right + 2.5 * u, bar.Y + bar.Height / 2), 2.2 * u, Soft);
    }

    private static void DrawStick(DrawingContext dc, Point c, double radius, short x, short y, bool clicked, Pen outline, Pen thin)
    {
        var knob = new Point(c.X + x / 32767.0 * radius * 0.42, c.Y - y / 32767.0 * radius * 0.42);
        var deflection = Math.Min(1, Math.Sqrt((double)x * x + (double)y * y) / 32767.0);
        Glow(dc, knob, radius * 1.9, clicked ? 1 : deflection * 0.7);
        dc.DrawEllipse(Ink, outline, c, radius, radius);
        dc.DrawEllipse(null, thin, c, radius * 0.82, radius * 0.82);
        var ring = new Pen(Lit, Math.Max(2, radius * 0.16));
        dc.DrawEllipse(clicked ? Lit : Well, ring, knob, radius * 0.5, radius * 0.5);
        dc.DrawEllipse(null, thin, knob, radius * 0.28, radius * 0.28);
    }

    private static void DrawDPad(DrawingContext dc, Point c, double arm, double len, PadButtons b, Pen pen)
    {
        var h = arm / 2;
        var cross = new StreamGeometry();
        using (var g = cross.Open())
        {
            g.BeginFigure(new Point(c.X - h, c.Y - h - len), true, true);
            g.PolyLineTo(new[]
            {
                new Point(c.X + h, c.Y - h - len), new Point(c.X + h, c.Y - h), new Point(c.X + h + len, c.Y - h),
                new Point(c.X + h + len, c.Y + h), new Point(c.X + h, c.Y + h), new Point(c.X + h, c.Y + h + len),
                new Point(c.X - h, c.Y + h + len), new Point(c.X - h, c.Y + h), new Point(c.X - h - len, c.Y + h),
                new Point(c.X - h - len, c.Y - h), new Point(c.X - h, c.Y - h),
            }, true, true);
        }
        cross.Freeze();
        if ((b & (PadButtons.DPadUp | PadButtons.DPadDown | PadButtons.DPadLeft | PadButtons.DPadRight)) != 0)
            Glow(dc, c, (len + h) * 2.2);
        dc.DrawEllipse(Ink, new Pen(Soft, 1), c, len + h + 1.5, len + h + 1.5);
        dc.DrawGeometry(Well, pen, cross);
        void Arm(bool on, Rect r)
        {
            if (on) dc.DrawRectangle(Lit, null, r);
        }
        Arm(b.HasFlag(PadButtons.DPadUp), new Rect(c.X - h, c.Y - h - len, arm, len));
        Arm(b.HasFlag(PadButtons.DPadDown), new Rect(c.X - h, c.Y + h, arm, len));
        Arm(b.HasFlag(PadButtons.DPadLeft), new Rect(c.X - h - len, c.Y - h, len, arm));
        Arm(b.HasFlag(PadButtons.DPadRight), new Rect(c.X + h, c.Y - h, len, arm));
    }

    private void DrawFace(DrawingContext dc, Point c, double r, bool pressed, string label, Pen pen)
    {
        if (pressed) Glow(dc, c, r * 3);
        dc.DrawEllipse(pressed ? Lit : Ink, pen, c, r, r);
        DrawLabel(dc, label, c, r * 1.25, pressed ? Ink : Lit);
    }

    private void DrawSmall(DrawingContext dc, Point c, double r, bool pressed, string glyph, Pen pen)
    {
        if (pressed) Glow(dc, c, r * 3);
        dc.DrawEllipse(pressed ? Lit : Well, pen, c, r, r);
        if (glyph.Length > 0) DrawLabel(dc, glyph, c, r * 1.1, pressed ? Ink : Lit);
    }

    private void DrawLabel(DrawingContext dc, string text, Point centre, double size, Brush brush)
    {
        if (size < 4) return;
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
            size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(ft, new Point(centre.X - ft.Width / 2, centre.Y - ft.Height / 2));
    }

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Brush HaloBrush()
    {
        var b = new RadialGradientBrush(new GradientStopCollection
        {
            new(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF), 0),
            new(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF), 0.4),
            new(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 1),
        });
        b.Freeze();
        return b;
    }

    private static Brush BodyGradient()
    {
        var b = new LinearGradientBrush(Color.FromRgb(0x24, 0x24, 0x24), Color.FromRgb(0x04, 0x04, 0x04), new Point(0.3, 0), new Point(0.6, 1));
        b.Freeze();
        return b;
    }
}

/// <summary>Square stick monitor with a crosshair and a dot, as in the PadForge mock-up.</summary>
public sealed class StickBox : FrameworkElement
{
    public static readonly DependencyProperty XProperty = DependencyProperty.Register(
        nameof(X), typeof(double), typeof(StickBox), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty YProperty = DependencyProperty.Register(
        nameof(Y), typeof(double), typeof(StickBox), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public double X { get => (double)GetValue(XProperty); set => SetValue(XProperty, value); }
    public double Y { get => (double)GetValue(YProperty); set => SetValue(YProperty, value); }

    private static readonly Pen Frame = FrozenPen(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF), 1.5);
    private static readonly Pen Cross = FrozenPen(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF), 1);

    protected override Size MeasureOverride(Size availableSize)
    {
        var side = Math.Min(150, Math.Min(availableSize.Width, availableSize.Height));
        return new Size(side, side);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size < 10) return;
        var rect = new Rect((ActualWidth - size) / 2, (ActualHeight - size) / 2, size, size);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)), Frame, rect, 12, 12);
        var c = new Point(rect.X + size / 2, rect.Y + size / 2);
        dc.DrawLine(Cross, new Point(c.X, rect.Top), new Point(c.X, rect.Bottom));
        dc.DrawLine(Cross, new Point(rect.Left, c.Y), new Point(rect.Right, c.Y));
        var reach = size / 2 - 12;
        var dot = new Point(c.X + Math.Clamp(X, -1, 1) * reach, c.Y - Math.Clamp(Y, -1, 1) * reach);
        dc.DrawEllipse(new RadialGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255)), null, dot, 16, 16);
        dc.DrawEllipse(Brushes.White, null, dot, 8, 8);
    }

    private static Pen FrozenPen(Color c, double t)
    {
        var p = new Pen(new SolidColorBrush(c), t);
        p.Freeze();
        return p;
    }
}
