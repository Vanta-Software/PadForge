using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.ComponentModel;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using PadForge.App.ViewModels;
using PadForge.Core.Model;

namespace PadForge.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        LoadLogo();

        // Chrome edge of the glass panels: one shared brush whose highlight turns toward the mouse.
        _edgeStops = new GradientStopCollection
        {
            new GradientStop(Color.FromArgb(0xD8, 0xFF, 0xFF, 0xFF), 0),
            new GradientStop(Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF), 0.28),
            new GradientStop(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF), 0.62),
            new GradientStop(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF), 1),
        };
        _edgeStops.Freeze();
        UpdateEdge(new Point(0.5, 0.5));
        Waves.Stepped += () => UpdateEdge(Waves.SmoothedPointer);

        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainViewModel vm)
            {
                vm.Rows.CollectionChanged += OnRowsChanged;
                vm.PropertyChanged += OnViewModelChanged;
                OnRowsChanged(null, null);
            }
        };
    }

    private readonly GradientStopCollection _edgeStops;
    private Point _edgeDirection;
    private bool _rowsFadeQueued;

    /// <summary>Feeds the mouse position to the background (spotlight, parallax, reflections).</summary>
    private void OnPointerMove(object sender, MouseEventArgs e) => Waves.SetPointer(e.GetPosition(Waves));

    private void UpdateEdge(Point pointer)
    {
        var dx = pointer.X - 0.5;
        var dy = pointer.Y - 0.5;
        var len = Math.Sqrt(dx * dx + dy * dy);
        // light comes from the pointer side; default: from the top left, like on the mock-up
        var dir = len < 0.05 ? new Point(-0.35, -0.94) : new Point(dx / len, dy / len);
        if (Math.Abs(dir.X - _edgeDirection.X) < 0.004 && Math.Abs(dir.Y - _edgeDirection.Y) < 0.004) return;
        _edgeDirection = dir;
        // a new frozen brush (resources handed to styles get frozen; DynamicResource repaints the borders)
        var brush = new LinearGradientBrush(_edgeStops,
            new Point(0.5 + dir.X * 0.5, 0.5 + dir.Y * 0.5),
            new Point(0.5 - dir.X * 0.5, 0.5 - dir.Y * 0.5));
        brush.Freeze();
        Resources["GlassEdgeBrush"] = brush;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsSettingsOpen) && ViewModel is { IsSettingsOpen: true })
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var grow = new DoubleAnimation(0.96, 1, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease };
            SettingsScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            SettingsScale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        }
    }

    /// <summary>Soft fade of the binding table when it is rebuilt (profile or mode change).</summary>
    private void FadeRows()
    {
        if (_rowsFadeQueued) return;
        _rowsFadeQueued = true;
        Dispatcher.BeginInvoke(() =>
        {
            _rowsFadeQueued = false;
            var fade = new DoubleAnimation(0.25, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
            RowsHost.BeginAnimation(OpacityProperty, fade);
        }, System.Windows.Threading.DispatcherPriority.Render);
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    /// <summary>
    /// Uses Assets\logo-mark.png (title bar) and Assets\logo.png (window icon) next to the
    /// executable when present, otherwise the "PF" text mark.
    /// </summary>
    private void LoadLogo()
    {
        var mark = Load("logo-mark.png");
        if (mark is not null)
        {
            LogoImage.Source = mark;
            LogoFallback.Visibility = Visibility.Collapsed;
        }
        if (Load("logo.png") is { } icon) Icon = icon;
    }

    private static BitmapImage? Load(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", name);
        if (!File.Exists(path)) return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException)
        {
            return null;
        }
    }

    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs? e)
    {
        EmptyHint.Visibility = ViewModel is { Rows.Count: 0 } ? Visibility.Visible : Visibility.Collapsed;
        if (e is { Action: NotifyCollectionChangedAction.Reset or NotifyCollectionChangedAction.Add } && IsLoaded) FadeRows();
    }

    private void OnAddClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel is { IsMacroMode: true } vm)
        {
            vm.AddBindingCommand.Execute(null); // only one kind of thing to add here
            return;
        }
        var menu = AddButton.ContextMenu!;
        menu.DataContext = DataContext;
        menu.PlacementTarget = AddButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximize(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    /// <summary>Raised when closing the window only hid it.</summary>
    public event Action? HiddenToTray;

    /// <summary>
    /// With "stay in the background", closing only hides the window. Quitting from the notification
    /// area, an update or the end of the Windows session really close it.
    /// </summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (ViewModel is not { GameMode.KeepRunning: true } vm || App.IsExiting) return;
        e.Cancel = true;
        vm.FlushSaves();
        Hide();
        vm.SetWindowVisible(false);
        HiddenToTray?.Invoke();
    }

    public void ShowFromTray()
    {
        ViewModel?.SetWindowVisible(true);
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private void OnProgramListOpened(object sender, EventArgs e) => ViewModel?.GameMode.RefreshPrograms();

    /// <summary>A borderless window overflows the screen by the resize border when maximized.</summary>
    private void OnStateChanged(object? sender, EventArgs e)
    {
        Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
        ViewModel?.SetWindowVisible(WindowState != WindowState.Minimized); // no live preview nobody sees
    }

    /// <summary>Records the suspend/resume shortcut while the "Modifier" button is armed.</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (ViewModel is not { IsCapturingHotkey: true } vm) return;
        e.Handled = true;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            vm.IsCapturingHotkey = false;
            return;
        }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin or Key.None)
        {
            return; // wait for the main key
        }

        var vk = (VirtualKey)KeyInterop.VirtualKeyFromKey(key);
        if (!Enum.IsDefined(vk))
        {
            vm.StatusMessage = "Cette touche ne peut pas servir de raccourci.";
            return;
        }

        var mods = Keyboard.Modifiers;
        vm.SetHotkey(new Hotkey(vk,
            Ctrl: mods.HasFlag(ModifierKeys.Control),
            Alt: mods.HasFlag(ModifierKeys.Alt),
            Shift: mods.HasFlag(ModifierKeys.Shift)));
    }
}
