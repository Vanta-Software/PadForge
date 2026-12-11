using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace PadForge.App.Controls;

/// <summary>
/// Animated background: white light ribbons slowly waving on deep black.
/// <para>
/// Rendering: geometry is rebuilt per frame (cheap: ~12 polylines) and composited by WPF's
/// DirectX pipeline; the progressive halo comes from a GPU <see cref="BlurEffect"/> on a
/// separate layer, so no per-pixel work happens on the CPU. Frames are driven by
/// <see cref="CompositionTarget.Rendering"/> (v-sync), capped at 60 FPS, and stop entirely
/// while the window is minimised or hidden. Everything runs on the UI thread, never on the
/// remapping threads, so it cannot add input latency.
/// </para>
/// Each wave is a sum of sines whose periods divide a 20-40 s base period, so every cycle loops seamlessly.
/// </summary>
public sealed class LightWavesBackground : Grid
{
    public static readonly DependencyProperty IsAnimatedProperty = DependencyProperty.Register(
        nameof(IsAnimated), typeof(bool), typeof(LightWavesBackground), new PropertyMetadata(true, (d, _) => ((LightWavesBackground)d).UpdateRunning()));

    public static readonly DependencyProperty SpeedProperty = DependencyProperty.Register(
        nameof(Speed), typeof(double), typeof(LightWavesBackground), new PropertyMetadata(1.0));

    public static readonly DependencyProperty BrightnessProperty = DependencyProperty.Register(
        nameof(Brightness), typeof(double), typeof(LightWavesBackground), new PropertyMetadata(1.0, (d, _) => ((LightWavesBackground)d).Redraw()));

    public bool IsAnimated { get => (bool)GetValue(IsAnimatedProperty); set => SetValue(IsAnimatedProperty, value); }
    public double Speed { get => (double)GetValue(SpeedProperty); set => SetValue(SpeedProperty, value); }
    public double Brightness { get => (double)GetValue(BrightnessProperty); set => SetValue(BrightnessProperty, value); }

    /// <summary>Normalised pointer position (0..1), smoothed; read by the window for the glass reflections.</summary>
    public Point SmoothedPointer => _pointer;

    /// <summary>Raised after each animation step (used to move the chrome reflections).</summary>
    public event Action? Stepped;

    private const double HaloScale = 0.5;
    private readonly WaveLayer _halo;
    private readonly WaveLayer _core;
    private readonly Border _spot;
    private readonly TranslateTransform _spotMove = new();

    private bool _subscribed;
    private Window? _window;
    private bool _windowVisible = true;
    private TimeSpan _lastFrame = TimeSpan.Zero;
    private double _time = 7.0; // seconds of animation time (start mid-cycle: nicer first frame)
    private Point _pointerTarget = new(0.5, 0.5);
    private Point _pointer = new(0.5, 0.5);

    public LightWavesBackground()
    {
        Background = new SolidColorBrush(Color.FromRgb(0x03, 0x03, 0x03));
        IsHitTestVisible = false;
        ClipToBounds = true;

        // The halo is drawn at half resolution then scaled up: it is blurred anyway, and the GPU
        // blur then touches 4x fewer pixels.
        _halo = new WaveLayer(this, halo: true)
        {
            Effect = new BlurEffect { Radius = HaloScale * 28, RenderingBias = RenderingBias.Performance, KernelType = KernelType.Gaussian },
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            RenderTransform = new ScaleTransform(1 / HaloScale, 1 / HaloScale),
        };
        _core = new WaveLayer(this, halo: false);

        // soft light following the mouse: reflections "behind" the glass panels
        _spot = new Border
        {
            Width = 1100,
            Height = 1100,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            RenderTransform = _spotMove,
            Background = new RadialGradientBrush(
                new GradientStopCollection
                {
                    new(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF), 0),
                    new(Color.FromArgb(0x08, 0xFF, 0xFF, 0xFF), 0.45),
                    new(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 1),
                }),
        };

        _spot.CacheMode = new BitmapCache(); // only moved by its transform: kept as a GPU texture
        Children.Add(_spot);
        Children.Add(_halo);
        Children.Add(_core);

        Loaded += (_, _) => AttachWindow();
        Unloaded += (_, _) => Stop();
        SizeChanged += (_, _) =>
        {
            _halo.Width = ActualWidth * HaloScale;
            _halo.Height = ActualHeight * HaloScale;
            Redraw();
        };
    }

    /// <summary>Called by the window on mouse move (position relative to this element).</summary>
    public void SetPointer(Point position)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        _pointerTarget = new Point(Math.Clamp(position.X / ActualWidth, 0, 1), Math.Clamp(position.Y / ActualHeight, 0, 1));
        if (!_subscribed) // static mode: follow immediately
        {
            _pointer = _pointerTarget;
            Redraw();
        }
    }

    internal double Time => _time;
    internal Point Pointer => _pointer;

    private void AttachWindow()
    {
        if (Window.GetWindow(this) is { } w)
        {
            _window = w;
            w.StateChanged += (_, _) => { _windowVisible = w.WindowState != WindowState.Minimized; UpdateRunning(); };
            w.IsVisibleChanged += (_, _) => { _windowVisible = w.IsVisible && w.WindowState != WindowState.Minimized; UpdateRunning(); };
        }
        UpdateRunning();
    }

    private void UpdateRunning()
    {
        if (IsAnimated && _windowVisible && IsLoaded) Start();
        else Stop();
        Redraw();
    }

    private void Start()
    {
        if (_subscribed) return;
        _subscribed = true;
        _lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnRendering;
    }

    private void Stop()
    {
        if (!_subscribed) return;
        _subscribed = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (_lastFrame != TimeSpan.Zero)
        {
            var dt = (now - _lastFrame).TotalSeconds;
            // ~60 FPS while PadForge is the active window; ~24 FPS behind a game, to leave the GPU to it
            var minInterval = _window is { IsActive: false } ? 1.0 / 25 : 1.0 / 62;
            if (dt < minInterval) return;
            dt = Math.Min(dt, 0.1);    // after a stall, do not jump
            _time += dt * Math.Clamp(Speed, 0.25, 2.0);
            var k = 1 - Math.Exp(-dt * 4); // pointer smoothing
            _pointer = new Point(_pointer.X + (_pointerTarget.X - _pointer.X) * k, _pointer.Y + (_pointerTarget.Y - _pointer.Y) * k);
        }
        _lastFrame = now;
        Redraw();
    }

    private void Redraw()
    {
        var b = Math.Clamp(Brightness, 0.2, 1.5);
        _halo.Opacity = Math.Min(1, 0.85 * b);
        _core.Opacity = Math.Min(1, 0.9 * b);
        _spot.Opacity = Math.Min(1, b);
        _spotMove.X = _pointer.X * ActualWidth - _spot.Width / 2;
        _spotMove.Y = _pointer.Y * ActualHeight - _spot.Height / 2;
        _halo.InvalidateVisual();
        _core.InvalidateVisual();
        Stepped?.Invoke();
    }

    // ------------------------------------------------------------------ waves

    /// <summary>
    /// One ribbon: y(x,t) = lerp(y0,y1,x) + Σ a·sin(2π(f·x + t/T) + φ); periods T divide <see cref="Cycle"/>.
    /// </summary>
    internal sealed record Wave(double Y0, double Y1, double Cycle, double Intensity, (double A, double F, double Div, double Phase)[] Terms, double Strand);

    internal static readonly Wave[] Waves =
    {
        // main diagonal streak (bottom-left → top-right), as on the mock-up
        new(0.70, 0.06, 28, 1.00, new[] { (0.060, 0.90, 1.0, 0.0), (0.022, 2.10, -2.0, 1.3) }, 7),
        new(0.74, 0.12, 28, 0.55, new[] { (0.050, 0.80, 1.0, 0.8), (0.030, 1.70, 3.0, 2.1) }, 5),
        // upper arc
        new(0.02, 0.05, 36, 0.45, new[] { (0.090, 0.55, 1.0, 0.3), (0.025, 1.30, -2.0, 0.0) }, 0),
        // lower sweep
        new(0.88, 1.00, 32, 0.42, new[] { (0.070, 1.10, -1.0, 1.0), (0.020, 2.40, 2.0, 0.4) }, 4),
        // right low ribbon
        new(1.02, 0.78, 24, 0.32, new[] { (0.050, 0.70, 1.0, 2.0), (0.018, 1.90, -2.0, 0.7) }, 0),
        // faint left ribbon crossing the others
        new(0.42, 0.62, 40, 0.24, new[] { (0.080, 0.60, -1.0, 0.5), (0.020, 1.50, 2.0, 1.9) }, 0),
    };

    /// <summary>Draws the waves; halo layer = thick strokes (blurred on GPU), core layer = thin bright strokes.</summary>
    private sealed class WaveLayer : FrameworkElement
    {
        private const int Samples = 28; // control points; smoothed with quadratic Béziers
        private static readonly Pen HaloPen = FrozenPen(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF), 16 * HaloScale);
        private static readonly Pen GlowPen = FrozenPen(Color.FromArgb(0x44, 0xFF, 0xFF, 0xFF), 5);
        private static readonly Pen CorePen = FrozenPen(Colors.White, 1.6);
        private static readonly Pen StrandPen = FrozenPen(Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF), 0.9);

        private readonly LightWavesBackground _owner;
        private readonly bool _halo;

        public WaveLayer(LightWavesBackground owner, bool halo)
        {
            _owner = owner;
            _halo = halo;
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext dc)
        {
            var w = ActualWidth;
            var h = ActualHeight;
            if (w < 10 || h < 10) return;
            var t = _owner.Time;
            var p = _owner.Pointer;
            // parallax: the ribbons lean slightly towards the pointer
            var scale = _halo ? HaloScale : 1;
            var parallaxY = (p.Y - 0.5) * 18 * scale;
            var parallaxX = (p.X - 0.5) * 24 * scale;

            foreach (var wave in Waves)
            {
                var pulse = 0.8 + 0.2 * Math.Sin(2 * Math.PI * t / wave.Cycle + wave.Y0 * 5);
                dc.PushOpacity(wave.Intensity * pulse);
                var main = Build(wave, w, h, t, parallaxX, parallaxY, 0);
                if (_halo)
                {
                    dc.DrawGeometry(null, HaloPen, main);
                }
                else
                {
                    dc.DrawGeometry(null, GlowPen, main);
                    dc.DrawGeometry(null, CorePen, main);
                    // silk: a thin strand twisting around the main line
                    if (wave.Strand > 0) dc.DrawGeometry(null, StrandPen, Build(wave, w, h, t, parallaxX, parallaxY, wave.Strand));
                }
                dc.Pop();
            }
        }

        private static StreamGeometry Build(Wave wave, double w, double h, double t, double px, double py, double strand)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                Span<Point> pts = stackalloc Point[Samples + 1];
                for (var i = 0; i <= Samples; i++)
                {
                    var x = -0.1 + 1.2 * i / Samples;
                    var y = wave.Y0 + (wave.Y1 - wave.Y0) * x;
                    foreach (var (a, f, div, phase) in wave.Terms)
                        y += a * Math.Sin(2 * Math.PI * (f * x + t * div / wave.Cycle) + phase);
                    var offset = strand == 0 ? 0 : strand * Math.Sin(2 * Math.PI * (1.6 * x - t * 2 / wave.Cycle));
                    pts[i] = new Point(x * w + px * (1 - x), y * h + py * x + offset);
                }
                // smooth curve: quadratic Béziers between mid-points (no visible joins, few segments to tessellate)
                c.BeginFigure(pts[0], false, false);
                for (var i = 1; i < Samples; i++)
                {
                    var mid = new Point((pts[i].X + pts[i + 1].X) / 2, (pts[i].Y + pts[i + 1].Y) / 2);
                    c.QuadraticBezierTo(pts[i], mid, true, false);
                }
                c.LineTo(pts[Samples], true, false);
            }
            g.Freeze();
            return g;
        }

        private static Pen FrozenPen(Color color, double thickness)
        {
            var pen = new Pen(new SolidColorBrush(color), thickness)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Bevel,
            };
            pen.Freeze();
            return pen;
        }
    }
}
