using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using PadForge.App.ViewModels;
using PadForge.Core.Storage;
using PadForge.Windows;

namespace PadForge.App;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private RemapHost? _host;
    private MainViewModel? _viewModel;
    private TrayIcon? _tray;
    private EventWaitHandle? _showRequest;
    private RegisteredWaitHandle? _showWait;

    public static string LogPath => Path.Combine(ProfileStore.DefaultRoot, "padforge.log");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.FirstOrDefault(a => a.StartsWith(DataArgument, StringComparison.Ordinal)) is { } folder)
            Environment.SetEnvironmentVariable("PADFORGE_DATA_DIR", folder[DataArgument.Length..]);

        // one instance per data folder (a test copy with PADFORGE_DATA_DIR may run beside the normal one)
        var instanceSuffix = "";
        if (Environment.GetEnvironmentVariable("PADFORGE_DATA_DIR") is { Length: > 0 })
            instanceSuffix = "." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(ProfileStore.DefaultRoot.ToUpperInvariant())))[..16];
        var startInBackground = e.Args.Contains(StartupRegistration.BackgroundArgument);
        var showRequestName = @"Local\PadForge.Show" + instanceSuffix;
        bool isFirst;
        try
        {
            _singleInstance = new Mutex(true, @"Local\PadForge.SingleInstance" + instanceSuffix, out isFirst);
        }
        catch (UnauthorizedAccessException) // held by a copy running as administrator
        {
            if (!startInBackground) MessageBox.Show("PadForge est déjà ouvert en administrateur.", "PadForge", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }
        // restarted as administrator: wait for the previous copy to close
        if (!isFirst && e.Args.Contains(RestartArgument))
        {
            try
            {
                isFirst = _singleInstance.WaitOne(TimeSpan.FromSeconds(15));
            }
            catch (AbandonedMutexException)
            {
                isFirst = true;
            }
        }
        if (!isFirst)
        {
            if (!startInBackground) ShowRunningInstance(showRequestName);
            Shutdown();
            return;
        }

        DispatcherUnhandledException += OnDispatcherException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Log("Erreur fatale : " + args.ExceptionObject);
            SafeShutdownHost();
        };

        ProfileStore store;
        try
        {
            store = new ProfileStore(ProfileStore.DefaultRoot);
            store.SeedDefaultsIfEmpty();
            store.SaveSettings(store.LoadSettings()); // fails early if the folder is not writable
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show("Impossible d'écrire les profils dans :\n" + ProfileStore.DefaultRoot + "\n\n" + ex.Message +
                            "\n\nVérifiez l'espace disque libre et les droits du dossier.",
                "PadForge", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return;
        }

        _host = new RemapHost(hidingJournalPath: Path.Combine(store.RootDirectory, "hidden-pads.json"));
        try
        {
            _host.Start();
        }
        catch (Exception ex)
        {
            Log("Démarrage impossible : " + ex);
            MessageBox.Show("Impossible d'initialiser la capture du clavier et de la souris :\n" + ex.Message,
                "PadForge", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return;
        }

        var startup = new StartupRegistration("PadForge" + instanceSuffix, Environment.ProcessPath!);
        _viewModel = new MainViewModel(store, _host, startup, Dispatcher);
        var window = new MainWindow { DataContext = _viewModel };
        MainWindow = window;

        _tray = new TrayIcon(window.ShowFromTray, () => _viewModel.ToggleSuspendCommand.Execute(null), Quit);
        window.HiddenToTray += OnHiddenToTray;
        _viewModel.PropertyChanged += (_, _) => UpdateTray();
        _viewModel.GameMode.PropertyChanged += (_, _) => UpdateTray();
        var profileBar = new ProfileBar();
        _viewModel.ProfileSwitched += profileBar.Announce;
        _host.BatteryLow += pad => Dispatcher.BeginInvoke(() => WarnLowBattery(pad));
        UpdateTray();

        _showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, showRequestName);
        _showWait = ThreadPool.RegisterWaitForSingleObject(_showRequest,
            (_, _) => Dispatcher.BeginInvoke(window.ShowFromTray), null, Timeout.Infinite, executeOnlyOnce: false);

        // started by Windows: stay in the notification area (unless that option was turned off since)
        if (startInBackground && _viewModel.GameMode.KeepRunning) _viewModel.SetWindowVisible(false);
        else
        {
            window.Show();
            // once the window is painted; not when Windows starts us hidden
            if (_viewModel.TakeTestWarning())
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () => MessageBox.Show(window,
                "PadForge est une version de test.\n\nCertaines fonctionnalités peuvent ne pas fonctionner et des bugs sont possibles.",
                "PadForge TEST-VERSION", MessageBoxButton.OK, MessageBoxImage.Warning));
        }
    }

    private const string RestartArgument = "--restart";
    private const string DataArgument = "--data=";

    public static void RestartAsAdministrator()
    {
        try
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" };
            start.ArgumentList.Add(RestartArgument);
            // Windows does not pass environment variables on to an elevated program
            if (Environment.GetEnvironmentVariable("PADFORGE_DATA_DIR") is { Length: > 0 } data) start.ArgumentList.Add(DataArgument + data);
            Process.Start(start)?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return; // the user said no to Windows
        }
        ((App)Current).Quit();
    }

    /// <summary>True once the application is really closing (not just hiding its window).</summary>
    public static bool IsExiting { get; private set; }

    public void Quit()
    {
        IsExiting = true;
        Shutdown();
    }

    /// <summary>Windows is closing the session, or an installer asks PadForge to close.</summary>
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        IsExiting = true;
        base.OnSessionEnding(e);
    }

    private string _trayText = "";
    private bool _batteryWarned; // the icon then stays, or the notification would vanish with it
    private bool _trayHintShown;

    private void UpdateTray()
    {
        if (_tray is null || _viewModel is null) return;
        var visible = _viewModel.GameMode.KeepRunning || _batteryWarned;
        if (_tray.Visible != visible) _tray.Visible = visible;
        var text = "PadForge · " + (_viewModel.IsSuspended ? "suspendu"
            : _viewModel.GameMode.ActiveGame?.Name ?? _viewModel.Selected?.Name ?? "aucun profil");
        if (text == _trayText) return; // raised often: only touch the icon on a real change
        _trayText = text;
        _tray.Update(text, _viewModel.IsSuspended ? "Reprendre" : "Suspendre");
    }

    private void WarnLowBattery(PhysicalPad pad)
    {
        if (_tray is null) return;
        _batteryWarned = _tray.Visible = true;
        _tray.ShowMessage("Manette bientôt à plat", $"{pad.Name} : {pad.Battery?.Text}.");
    }

    private void OnHiddenToTray()
    {
        if (_trayHintShown) return;
        _trayHintShown = true;
        _tray?.ShowMessage("PadForge reste actif", "Il attend vos jeux en arrière-plan. Cliquez sur l'icône pour l'ouvrir, clic droit pour quitter.");
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    /// <summary>Asks the copy already running to show its window.</summary>
    private static void ShowRunningInstance(string eventName)
    {
        if (EventWaitHandle.TryOpenExisting(eventName, out var request))
        {
            AllowSetForegroundWindow(-1); // any process: the running copy may come to the front
            using (request) request.Set();
            return;
        }
        MessageBox.Show("PadForge est déjà ouvert.", "PadForge", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log("Erreur interface : " + e.Exception);
        MessageBox.Show("Une erreur inattendue s'est produite :\n" + e.Exception.Message +
                        "\n\nDétails enregistrés dans " + LogPath, "PadForge", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _showWait?.Unregister(null);
        _showRequest?.Dispose();
        _tray?.Dispose();
        _viewModel?.Dispose();
        SafeShutdownHost();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    private void SafeShutdownHost()
    {
        var host = Interlocked.Exchange(ref _host, null);
        try
        {
            host?.Dispose();
        }
        catch (Exception ex)
        {
            Log("Arrêt : " + ex);
        }
    }

    public static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch
        {
            // logging must never crash the app
        }
    }
}
