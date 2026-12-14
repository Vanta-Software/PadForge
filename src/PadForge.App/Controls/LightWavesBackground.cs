using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace PadForge.App.Controls;

/// <summary>
/// Animated background: a picture that waves slowly on deep black. The picture is the one of
/// <see cref="ImagePath"/>, or the white light ribbons, drawn once at start.
/// <para>
/// Rendering: the picture is the texture of a flat mesh whose points ripple, so the graphics card does
/// all the pixel work and a frame costs the processor a few thousand additions. Frames follow the screen
/// refresh, 60 a second, and stop while the window is minimised or hidden. Everything runs on the UI
/// thread, never on the remapping threads.
/// </para>
/// </summary>
public sealed class LightWavesBackground : Grid
{
    public static readonly DependencyProperty IsAnimatedProperty = DependencyProperty.Register(
        nameof(IsAnimated), typeof(bool), typeof(LightWavesBackground), new PropertyMetadata(true, (d, _) => ((LightWavesBackground)d).UpdateRunning()));

    public static readonly DependencyProperty SpeedProperty = DependencyProperty.Register(
        nameof(Speed), typeof(double), typeof(LightWavesBackground), new PropertyMetadata(1.0));

    public static readonly DependencyProperty BrightnessProperty = DependencyProperty.Register(
        nameof(Brightness), typeof(double), typeof(LightWavesBackground), new PropertyMetadata(1.0, (d, _) => ((LightWavesBackground)d).Redraw()));

    public static readonly DependencyProperty ImagePathProperty = DependencyProperty.Register(
        nameof(ImagePath), typeof(string), typeof(LightWavesBackground), new PropertyMetadata(null, (d, _) => ((LightWavesBackground)d).LoadPicture()));

    public static readonly DependencyProperty IsStillProperty = DependencyProperty.Register(
        nameof(IsStill), typeof(bool), typeof(LightWavesBackground), new PropertyMetadata(false, (d, _) => ((LightWavesBackground)d).UpdateRunning()));

    /// <summary>The user's own picture: shown as it is, neither rippled nor leaning.</summary>
    public bool IsStill { get => (bool)GetValue(IsStillProperty); set => SetValue(IsStillProperty, value); }
    public bool IsAnimated { get => (bool)GetValue(IsAnimatedProperty); set => SetValue(IsAnimatedProperty, value); }
    public double Speed { get => (double)GetValue(SpeedProperty); set => SetValue(SpeedProperty, value); }
    public double Brightness { get => (double)GetValue(BrightnessProperty); set => SetValue(BrightnessProperty, value); }

    /// <summary>Picture to show, or null for the ribbons.</summary>
    public string? ImagePath { get => (string?)GetValue(ImagePathProperty); set => SetValue(ImagePathProperty, value); }

    /// <summary>Normalised pointer position (0..1), smoothed; read by the window for the glass reflections.</summary>
    public Point SmoothedPointer => _pointer;

    /// <summary>Raised after each animation step (used to move the chrome reflections).</summary>
    public event Action? Stepped;

    private const double FrameSeconds = 1.0 / 60;
    private const int Columns = 64, Rows = 36;
    private const double Overscan = 1.08; // the rippling edges stay outside the window

    private readonly Viewport3D _view = new() { IsHitTestVisible = false };
    private readonly OrthographicCamera _camera = new() { Position = new Point3D(0, 0, 10), LookDirection = new Vector3D(0, 0, -1) };
    private readonly MeshGeometry3D _mesh = new();
    private readonly ImageBrush _brush = new() { ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 1, 1) };
    private readonly Border _spot;
    private readonly TranslateTransform _spotMove = new();
    private ImageSource? _ribbons;

    private bool _subscribed;
    private TimeSpan _lastFrame = TimeSpan.Zero;
    private double _nextFrame;
    private bool _windowVisible = true;
    private double _time = 7.0;
    private Point _pointerTarget = new(0.5, 0.5);
    private Point _pointer = new(0.5, 0.5);

    public LightWavesBackground()
    {
        Background = new SolidColorBrush(Color.FromRgb(0x03, 0x03, 0x03));
        IsHitTestVisible = false;
        ClipToBounds = true;

        for (var row = 0; row < Rows; row++)
        for (var column = 0; column < Columns; column++)
        {
            var i = row * (Columns + 1) + column;
            foreach (var index in new[] { i, i + Columns + 1, i + 1, i + 1, i + Columns + 1, i + Columns + 2 })
                _mesh.TriangleIndices.Add(index);
        }
        var scene = new Model3DGroup();
        scene.Children.Add(new AmbientLight(Colors.White)); // the picture keeps its own colours
        scene.Children.Add(new GeometryModel3D(_mesh, new DiffuseMaterial(_brush)));
        // the picture fills the window: smoothing the mesh edges would cost 150 MB for nothing
        RenderOptions.SetEdgeMode(_view, EdgeMode.Aliased);
        _view.Camera = _camera;
        _view.Children.Add(new ModelVisual3D { Content = scene });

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

        Children.Add(_view);
        Children.Add(_spot);

        Loaded += (_, _) => { LoadPicture(); AttachWindow(); };
        Unloaded += (_, _) => Stop();
        SizeChanged += (_, _) => { MapTexture(); Redraw(); };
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

    private void AttachWindow()
    {
        if (Window.GetWindow(this) is { } w)
        {
            w.StateChanged += (_, _) => { _windowVisible = w.WindowState != WindowState.Minimized; UpdateRunning(); };
            w.IsVisibleChanged += (_, _) => { _windowVisible = w.IsVisible && w.WindowState != WindowState.Minimized; UpdateRunning(); };
        }
        UpdateRunning();
    }

    private void UpdateRunning()
    {
        if (IsAnimated && !IsStill && _windowVisible && IsLoaded) Start();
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
        if (_lastFrame == TimeSpan.Zero) _nextFrame = now.TotalSeconds;
        // one frame per 60th of a second on average, whatever the screen refreshes at (2 ms of jitter allowed)
        if (now.TotalSeconds < _nextFrame - 0.002 || now == _lastFrame) return;
        _nextFrame = Math.Max(_nextFrame + FrameSeconds, now.TotalSeconds);
        if (_lastFrame != TimeSpan.Zero)
        {
            var dt = Math.Min((now - _lastFrame).TotalSeconds, 0.1); // after a stall, do not jump
            _time += dt * Math.Clamp(Speed, 0.25, 2.0);
            var k = 1 - Math.Exp(-dt * 4); // pointer smoothing
            _pointer = new Point(_pointer.X + (_pointerTarget.X - _pointer.X) * k, _pointer.Y + (_pointerTarget.Y - _pointer.Y) * k);
        }
        _lastFrame = now;
        Redraw();
    }

    // ------------------------------------------------------------------ picture

    /// <summary>A file that cannot be read leaves the ribbons.</summary>
    private void LoadPicture()
    {
        var picture = TryLoad(ImagePath);
        _brush.ImageSource = picture ?? (ImageSource)(_ribbons ??= DrawRibbons(1920));
        if (picture is not null) _ribbons = null; // not kept in memory for nothing
        MapTexture();
        Redraw();
    }

    public static BitmapImage? TryLoad(string? path, int maxWidth = 1920)
    {
        if (path is null) return null;
        try
        {
            int width;
            using (var file = File.OpenRead(path))
                width = BitmapDecoder.Create(file, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0].PixelWidth;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad; // the file is not kept open
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            if (width > maxWidth) image.DecodePixelWidth = maxWidth; // a huge photo would only waste memory
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
            or FileFormatException or ArgumentException or OverflowException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    /// <summary>Fills the window like "UniformToFill": the middle of the picture, never stretched.</summary>
    private void MapTexture()
    {
        if (_brush.ImageSource is not { } image || ActualWidth < 10 || ActualHeight < 10) return;
        var ratio = ActualWidth / ActualHeight / (image.Width / image.Height);
        double width = Math.Min(1, ratio), height = Math.Min(1, 1 / ratio);
        var points = new PointCollection((Columns + 1) * (Rows + 1));
        for (var row = 0; row <= Rows; row++)
        for (var column = 0; column <= Columns; column++)
            points.Add(new Point(0.5 + ((double)column / Columns - 0.5) * width, 0.5 + ((double)row / Rows - 0.5) * height));
        points.Freeze();
        _mesh.TextureCoordinates = points;
    }

    private void Redraw()
    {
        var w = ActualWidth;
        var h = ActualHeight;
        var b = Math.Clamp(Brightness, 0.2, 1.5);
        _view.Opacity = Math.Min(1, 0.8 * b);
        _spot.Opacity = Math.Min(1, b);
        _spotMove.X = _pointer.X * w - _spot.Width / 2;
        _spotMove.Y = _pointer.Y * h - _spot.Height / 2;
        if (w >= 10 && h >= 10)
        {
            _camera.Width = w;
            var t = _time * 2 * Math.PI;
            var amplitude = IsStill ? 0 : h * 0.022;
            var overscan = IsStill ? 1 : Overscan;
            // parallax: the picture leans slightly towards the pointer
            double leanX = IsStill ? 0 : (_pointer.X - 0.5) * 14, leanY = IsStill ? 0 : (0.5 - _pointer.Y) * 10;
            var points = new Point3DCollection((Columns + 1) * (Rows + 1));
            for (var row = 0; row <= Rows; row++)
            for (var column = 0; column <= Columns; column++)
            {
                double u = (double)column / Columns, v = (double)row / Rows;
                var x = (u - 0.5) * w * overscan + leanX + 0.4 * amplitude * Math.Sin(2 * Math.PI * 1.3 * v + t / 11);
                var y = (0.5 - v) * h * overscan + leanY + amplitude * Math.Sin(2 * Math.PI * 1.4 * u + t / 9)
                    + 0.5 * amplitude * Math.Sin(2 * Math.PI * (2.7 * u + v) - t / 6);
                points.Add(new Point3D(x, y, 0));
            }
            points.Freeze();
            _mesh.Positions = points;
        }
        Stepped?.Invoke();
    }

    // ------------------------------------------------------------------ ribbons

    private static readonly Pen[] HaloPens = new[] { 44.0, 32, 23, 15, 9 }
        .Select(width => FrozenPen(Color.FromArgb(0x09, 0xFF, 0xFF, 0xFF), width)).ToArray();

    /// <summary>The white ribbons as one picture: faint wide strokes for the halo, thin bright ones on top.</summary>
    public static ImageSource DrawRibbons(int width)
    {
        const int w = 1920, h = 1080;
        const double t = 7;
        var glow = FrozenPen(Color.FromArgb(0x44, 0xFF, 0xFF, 0xFF), 5);
        var core = FrozenPen(Colors.White, 1.6);
        var strand = FrozenPen(Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF), 0.9);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, w, h));
            foreach (var wave in Waves)
            {
                dc.PushOpacity(wave.Intensity * (0.8 + 0.2 * Math.Sin(2 * Math.PI * t / wave.Cycle + wave.Y0 * 5)));
                var main = Build(wave, w, h, t, 0, 0, 0);
                foreach (var pen in HaloPens) dc.DrawGeometry(null, pen, main);
                dc.DrawGeometry(null, glow, main);
                dc.DrawGeometry(null, core, main);
                // silk: a thin strand twisting around the main line
                if (wave.Strand > 0) dc.DrawGeometry(null, strand, Build(wave, w, h, t, 0, 0, wave.Strand));
                dc.Pop();
            }
        }
        var dpi = 96.0 * width / w; // the same drawing, smaller for the thumbnail
        var bitmap = new RenderTargetBitmap(width, width * h / w, dpi, dpi, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private const int Samples = 28; // control points; smoothed with quadratic Béziers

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
