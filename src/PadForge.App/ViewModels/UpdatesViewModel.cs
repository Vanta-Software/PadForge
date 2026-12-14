using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows.Input;
using System.Windows.Threading;
using PadForge.Core.Model;
using PadForge.Core.Updates;
using PadForge.Windows;

namespace PadForge.App.ViewModels;

/// <summary>
/// "Mises à jour" section and title-bar badge. Checks GitHub shortly after startup and every 6 hours
/// (when enabled). Installing downloads the installer, verifies its SHA-256, then runs it silently:
/// it closes PadForge, updates it in place, keeps the profiles and restarts it.
/// </summary>
public sealed class UpdatesViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan FirstCheckDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

    private readonly UpdateSettings _settings;
    private readonly Action _saveSettings;
    private readonly Action _shutdown;
    private readonly Updater? _updater;
    private readonly DispatcherTimer _timer;
    private CancellationTokenSource? _cts;

    private ReleaseInfo? _available;
    private bool _isBusy;
    private double _progress;
    private string _status = "";
    private bool _isPromptOpen;
    private string? _promptedVersion; // the launch pop-up is shown once per version and session

    public UpdatesViewModel(UpdateSettings settings, Action saveSettings, Action shutdown, Dispatcher dispatcher)
    {
        _settings = settings;
        _saveSettings = saveSettings;
        _shutdown = shutdown;
        if (Updater.ConfiguredRepository is { } repo)
            _updater = new Updater(repo, Updater.RunningVersion, Updater.DefaultDownloadDirectory);

        CheckCommand = new RelayCommand(() => _ = CheckAsync(manual: true), () => _updater is not null && !IsBusy);
        InstallCommand = new RelayCommand(() => _ = InstallAsync(), () => _available is not null && !IsBusy);
        SkipCommand = new RelayCommand(Skip, () => _available is not null && !IsBusy);
        OpenReleaseCommand = new RelayCommand(OpenReleasePage, () => _updater is not null);
        LaterCommand = new RelayCommand(() => IsPromptOpen = false, () => !IsBusy);

        _status = _updater is null ? "Vérification des mises à jour non configurée dans cette version." : "";
        _timer = new DispatcherTimer(FirstCheckDelay, DispatcherPriority.Background, (_, _) => OnTimer(), dispatcher);
        if (_updater is not null && _settings.CheckAutomatically) _timer.Start();
    }

    /// <summary>Written after every version number shown in the app.</summary>
    private const string TestSuffix = " TEST-VERSION";

    public string CurrentVersionText => "Version installée : " + Updater.RunningVersion.ToString(3) + TestSuffix +
                                        (Updater.IsInstalledCopy ? "" : " (portable)");

    public bool CheckAutomatically
    {
        get => _settings.CheckAutomatically;
        set
        {
            if (_settings.CheckAutomatically == value) return;
            _settings.CheckAutomatically = value;
            _saveSettings();
            OnPropertyChanged();
            if (value && _updater is not null)
            {
                _timer.Interval = FirstCheckDelay;
                _timer.Start();
            }
            else
            {
                _timer.Stop();
            }
        }
    }

    /// <summary>Newer release found (null when up to date or not checked yet).</summary>
    public ReleaseInfo? Available
    {
        get => _available;
        private set
        {
            if (!SetField(ref _available, value)) return;
            OnPropertyChanged(nameof(HasUpdate));
            OnPropertyChanged(nameof(BadgeText));
            OnPropertyChanged(nameof(InstallLabel));
            OnPropertyChanged(nameof(Notes));
            OnPropertyChanged(nameof(PromptTitle));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public bool HasUpdate => _available is not null;
    public string BadgeText => _available is null ? "" : $"Mise à jour {_available.Version.ToString(3)}{TestSuffix}";
    public string InstallLabel => _available is null ? "" :
        Updater.IsInstalledCopy ? $"Installer la version {_available.Version.ToString(3)}{TestSuffix}" : "Télécharger la nouvelle version";
    public string Notes => string.IsNullOrWhiteSpace(_available?.Notes) ? "" : PlainText(_available!.Notes);

    /// <summary>GitHub release notes are Markdown: show them as plain text (bold markers removed, "- " → "•").</summary>
    private static string PlainText(string markdown)
    {
        var lines = markdown.Replace("\r\n", "\n").Split('\n').Select(line =>
        {
            var l = line.Replace("**", "").Replace("__", "").Replace("`", "").TrimEnd();
            var trimmed = l.TrimStart();
            if (trimmed.StartsWith("- ") || trimmed.StartsWith("* ")) l = "•  " + trimmed[2..];
            return l.TrimStart('#', ' ');
        });
        return string.Join("\n", lines).Trim();
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetField(ref _isBusy, value)) CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>Download progress, 0–1.</summary>
    public double Progress { get => _progress; private set => SetField(ref _progress, value); }

    public string Status { get => _status; private set => SetField(ref _status, value); }

    public ICommand CheckCommand { get; }
    public ICommand InstallCommand { get; }
    public ICommand SkipCommand { get; }
    public ICommand OpenReleaseCommand { get; }
    public ICommand LaterCommand { get; }

    /// <summary>Pop-up shown when an automatic check finds a new version.</summary>
    public bool IsPromptOpen { get => _isPromptOpen; private set => SetField(ref _isPromptOpen, value); }

    public string PromptTitle => _available is null ? "" : $"PadForge {_available.Version.ToString(3)}{TestSuffix} est disponible";

    private void OnTimer()
    {
        _timer.Interval = CheckInterval;
        if (!IsBusy) _ = CheckAsync(manual: false);
    }

    private async Task CheckAsync(bool manual)
    {
        if (_updater is null || IsBusy) return;
        IsBusy = true;
        if (manual) Status = "Recherche d'une nouvelle version…";
        try
        {
            var latest = await _updater.GetLatestAsync(CancellationToken.None);
            if (latest is null || !latest.IsNewerThan(_updater.CurrentVersion))
            {
                Available = null;
                Status = $"PadForge est à jour (vérifié à {DateTime.Now:HH:mm}).";
            }
            else if (!manual && _settings.SkippedVersion == latest.Version.ToString(3))
            {
                Status = $"Version {latest.Version.ToString(3)}{TestSuffix} ignorée. « Vérifier maintenant » pour la proposer à nouveau.";
            }
            else
            {
                Available = latest;
                Status = $"La version {latest.Version.ToString(3)}{TestSuffix} est disponible.";
                var version = latest.Version.ToString(3);
                if (!manual && _promptedVersion != version)
                {
                    _promptedVersion = version;
                    IsPromptOpen = true;
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or UpdateException or System.Text.Json.JsonException)
        {
            // automatic checks stay silent offline; manual ones explain
            if (manual || HasUpdate) Status = "Vérification impossible : " + Describe(ex);
            App.Log("Mise à jour : " + ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task InstallAsync()
    {
        if (_updater is null || _available is not { } release || IsBusy) return;
        if (!Updater.IsInstalledCopy)
        {
            // portable copy: nothing to install over, let the user pick the zip or the installer
            OpenUrl(release.PageUrl.Length > 0 ? release.PageUrl : _updater.ReleasesPage);
            return;
        }

        IsBusy = true;
        Progress = 0;
        Status = "Téléchargement de la mise à jour…";
        _cts = new CancellationTokenSource();
        try
        {
            var progress = new Progress<double>(p =>
            {
                Progress = p;
                Status = $"Téléchargement de la mise à jour… {p:P0}";
            });
            var path = await _updater.DownloadSetupAsync(release, progress, _cts.Token);
            Status = "Empreinte SHA-256 vérifiée. Lancement de l'installateur…";
            if (!Updater.LaunchInstaller(path))
            {
                Status = "Installation annulée (autorisation administrateur refusée).";
                return;
            }
            App.Log($"Mise à jour vers {release.Version.ToString(3)} lancée.");
            _shutdown(); // the installer replaces the files, then starts PadForge again
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or UpdateException or IOException or UnauthorizedAccessException)
        {
            Status = "Mise à jour impossible : " + Describe(ex);
            App.Log("Mise à jour : " + ex);
        }
        finally
        {
            IsBusy = false;
            Progress = 0;
        }
    }

    private void Skip()
    {
        if (_available is null) return;
        _settings.SkippedVersion = _available.Version.ToString(3);
        _saveSettings();
        Status = $"Version {_settings.SkippedVersion}{TestSuffix} ignorée.";
        IsPromptOpen = false;
        Available = null;
    }

    private void OpenReleasePage()
    {
        if (_updater is null) return;
        OpenUrl(_available?.PageUrl is { Length: > 0 } page ? page : _updater.ReleasesPage);
    }

    private static void OpenUrl(string url)
    {
        if (!url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            App.Log("Ouverture du lien : " + ex.Message);
        }
    }

    private static string Describe(Exception ex) => ex switch
    {
        UpdateException => ex.Message,
        HttpRequestException => "pas de connexion à GitHub.",
        TaskCanceledException => "délai dépassé.",
        IOException => "écriture du fichier impossible (espace disque ?).",
        _ => ex.Message,
    };

    public void Dispose()
    {
        _timer.Stop();
        _cts?.Cancel();
        _updater?.Dispose();
    }
}
