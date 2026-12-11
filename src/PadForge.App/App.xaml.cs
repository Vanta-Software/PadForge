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

    public static string LogPath => Path.Combine(ProfileStore.DefaultRoot, "padforge.log");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // one instance per data folder (a test copy with PADFORGE_DATA_DIR may run beside the normal one)
        var instanceName = @"Local\PadForge.SingleInstance";
        if (Environment.GetEnvironmentVariable("PADFORGE_DATA_DIR") is { Length: > 0 })
            instanceName += "." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(ProfileStore.DefaultRoot.ToUpperInvariant())))[..16];
        _singleInstance = new Mutex(true, instanceName, out var isFirst);
        if (!isFirst)
        {
            MessageBox.Show("PadForge est déjà ouvert.", "PadForge", MessageBoxButton.OK, MessageBoxImage.Information);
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

        _host = new RemapHost();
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

        _viewModel = new MainViewModel(store, _host, Dispatcher);
        var window = new MainWindow { DataContext = _viewModel };
        MainWindow = window;
        window.Show();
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
