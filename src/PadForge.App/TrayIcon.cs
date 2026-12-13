using System.IO;
using Forms = System.Windows.Forms;

namespace PadForge.App;

/// <summary>Icon of the notification area, shown while PadForge may run without its window.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ToolStripMenuItem _suspend;

    public TrayIcon(Action open, Action toggleSuspend, Action exit)
    {
        var menu = new Forms.ContextMenuStrip();
        var openItem = new Forms.ToolStripMenuItem("Ouvrir PadForge", null, (_, _) => open());
        openItem.Font = new System.Drawing.Font(openItem.Font, System.Drawing.FontStyle.Bold);
        _suspend = new Forms.ToolStripMenuItem("Suspendre", null, (_, _) => toggleSuspend());
        menu.Items.Add(openItem);
        menu.Items.Add(_suspend);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(new Forms.ToolStripMenuItem("Quitter PadForge", null, (_, _) => exit()));

        _icon = new Forms.NotifyIcon { Icon = LoadIcon(), Text = "PadForge", ContextMenuStrip = menu };
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) open(); };
        _icon.BalloonTipClicked += (_, _) => open();
    }

    public bool Visible { get => _icon.Visible; set => _icon.Visible = value; }

    public void Update(string text, string suspendLabel)
    {
        _icon.Text = text.Length > 120 ? text[..120] : text; // Windows limit: 127 characters
        _suspend.Text = suspendLabel;
    }

    public void ShowMessage(string title, string text) => _icon.ShowBalloonTip(5000, title, text, Forms.ToolTipIcon.None);

    private static System.Drawing.Icon LoadIcon()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "padforge.ico");
        return File.Exists(path) ? new System.Drawing.Icon(path, Forms.SystemInformation.SmallIconSize) : System.Drawing.SystemIcons.Application;
    }

    public void Dispose()
    {
        _icon.Visible = false; // otherwise a ghost icon stays until the mouse passes over it
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
    }
}
