using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace PadForge.App;

/// <summary>Small bar at the top left of the screen naming the profile just switched to. Never takes focus or clicks.</summary>
public sealed class ProfileBar : Window
{
    private readonly TextBlock _text = new() { Foreground = Brushes.White, FontSize = 15, MaxWidth = 360, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly DispatcherTimer _hide;

    public ProfileBar()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        Left = SystemParameters.WorkArea.Left + 12;
        Top = SystemParameters.WorkArea.Top + 12;
        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x10, 0x10, 0x10)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 7, 14, 8),
            Child = _text,
        };
        _hide = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _hide.Tick += (_, _) => { _hide.Stop(); Hide(); };
    }

    public void Announce(string profile)
    {
        _text.Text = profile;
        Show();
        _hide.Stop();
        _hide.Start();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        const int exStyle = -20, clickThrough = 0x20, toolWindow = 0x80, noActivate = 0x08000000;
        var handle = new WindowInteropHelper(this).Handle;
        SetWindowLong(handle, exStyle, GetWindowLong(handle, exStyle) | clickThrough | toolWindow | noActivate);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(nint window, int index, int value);
}
