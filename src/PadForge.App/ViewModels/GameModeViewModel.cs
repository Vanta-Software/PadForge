using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using PadForge.Core.Engine;
using PadForge.Core.Model;
using PadForge.Windows;

namespace PadForge.App.ViewModels;

/// <summary>What the "Jeux" mode needs from the main screen.</summary>
public interface IGameModeHost
{
    ObservableCollection<ProfileViewModel> Profiles { get; }
    ProfileViewModel? Selected { get; }
    bool IsSuspended { get; }

    /// <summary>Applies a decision without overwriting the profile remembered for the next start.</summary>
    void ApplyGameMode(GameModeAction action);

    /// <summary>Profile that copies the pad onto a virtual Xbox pad: an existing one, or a new one.</summary>
    ProfileViewModel GetOrCreateXboxProfile();

    void SaveSettings();
}

/// <summary>One watched game.</summary>
public sealed class GameRowViewModel : ObservableObject
{
    private readonly GameModeViewModel _owner;
    private bool _isRunning;

    public GameRowViewModel(GameModeViewModel owner, GameEntry entry)
    {
        _owner = owner;
        Entry = entry;
        RemoveCommand = new RelayCommand(() => _owner.Remove(this));
    }

    public GameEntry Entry { get; }
    public string Name => Entry.Name;
    public string Executable => Entry.Executable;
    public ICommand RemoveCommand { get; }

    /// <summary>Profiles offered by the row's list.</summary>
    public ObservableCollection<ProfileViewModel> Profiles => _owner.Profiles;

    public bool Enabled
    {
        get => Entry.Enabled;
        set
        {
            if (Entry.Enabled == value) return;
            Entry.Enabled = value;
            OnPropertyChanged();
            _owner.OnGamesChanged();
        }
    }

    public ProfileViewModel? Profile
    {
        get => _owner.Profiles.FirstOrDefault(p => p.Id == Entry.ProfileId);
        set
        {
            if (Entry.ProfileId == value?.Id) return;
            Entry.ProfileId = value?.Id;
            OnPropertyChanged();
            _owner.OnGamesChanged();
        }
    }

    public bool IsRunning { get => _isRunning; set => SetField(ref _isRunning, value); }
}

/// <summary>
/// "Jeux" mode: watches the running processes, activates the profile of a game when it starts and
/// restores the previous profile when it stops.
/// </summary>
public sealed class GameModeViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);

    private readonly GameModeSettings _settings;
    private readonly IGameModeHost _host;
    private readonly Dispatcher _dispatcher;
    private readonly StartupRegistration _startup;
    private readonly GameModeTracker _tracker = new();
    private readonly Timer _timer;
    private volatile bool _watching;
    private volatile bool _disposed;

    private bool _isOpen;
    private string _status = "";
    private string _message = "";
    private RunningProgram? _selectedProgram;

    public GameModeViewModel(GameModeSettings settings, IGameModeHost host, StartupRegistration startup, Dispatcher dispatcher)
    {
        _settings = settings;
        _host = host;
        _startup = startup;
        _dispatcher = dispatcher;
        Games = new ObservableCollection<GameRowViewModel>(settings.Games.Select(g => new GameRowViewModel(this, g)));

        OpenCommand = new RelayCommand(() => { RefreshPrograms(); Message = ""; IsOpen = true; });
        CloseCommand = new RelayCommand(() => IsOpen = false);
        AddGtaCommand = new RelayCommand(() => Add(KnownGame.Gta5.Name, KnownGame.Gta5.Executable));
        AddProgramCommand = new RelayCommand(() => { if (SelectedProgram is { } p) Add(p.Title, p.Executable); }, () => SelectedProgram is not null);
        BrowseCommand = new RelayCommand(Browse);

        _timer = new Timer(_ => Poll(), null, Timeout.Infinite, Timeout.Infinite);
        UpdateWatching();
        UpdateStatus();
    }

    public ObservableCollection<ProfileViewModel> Profiles => _host.Profiles;
    public ObservableCollection<GameRowViewModel> Games { get; }
    public ObservableCollection<RunningProgram> Programs { get; } = new();

    public ICommand OpenCommand { get; }
    public ICommand CloseCommand { get; }
    public ICommand AddGtaCommand { get; }
    public ICommand AddProgramCommand { get; }
    public ICommand BrowseCommand { get; }

    public bool IsOpen { get => _isOpen; set => SetField(ref _isOpen, value); }

    /// <summary>Current state: waiting, or the game being played.</summary>
    public string Status { get => _status; private set => SetField(ref _status, value); }

    /// <summary>Result of the last action in the panel.</summary>
    public string Message { get => _message; private set => SetField(ref _message, value); }

    public GameEntry? ActiveGame => _tracker.ActiveGame;
    public bool IsPlaying => ActiveGame is not null;

    /// <summary>Text of the title bar button.</summary>
    public string BadgeText => ActiveGame is { } g ? "Jeux · " + g.Name : "Jeux";

    public bool HasNoGame => Games.Count == 0;
    public bool CanAddGta => Games.All(g => !g.Executable.Equals(KnownGame.Gta5.Executable, StringComparison.OrdinalIgnoreCase));

    public RunningProgram? SelectedProgram { get => _selectedProgram; set => SetField(ref _selectedProgram, value); }

    public bool Enabled
    {
        get => _settings.Enabled;
        set
        {
            if (_settings.Enabled == value) return;
            _settings.Enabled = value;
            OnPropertyChanged();
            OnGamesChanged();
        }
    }

    /// <summary>Closing the window keeps PadForge in the notification area.</summary>
    public bool KeepRunning
    {
        get => _settings.KeepRunningInBackground;
        set
        {
            if (_settings.KeepRunningInBackground == value) return;
            _settings.KeepRunningInBackground = value;
            _host.SaveSettings();
            OnPropertyChanged();
        }
    }

    public bool StartWithWindows
    {
        get => _startup.IsEnabled;
        set
        {
            try
            {
                _startup.IsEnabled = value;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                Message = "Windows a refusé de modifier le démarrage automatique : " + ex.Message;
            }
            OnPropertyChanged();
        }
    }

    // ------------------------------------------------------------------ games

    private void Add(string name, string executable)
    {
        if (Games.Any(g => g.Executable.Equals(executable, StringComparison.OrdinalIgnoreCase)))
        {
            Message = $"« {executable} » est déjà dans la liste.";
            return;
        }
        var first = Games.Count == 0;
        var profile = _host.GetOrCreateXboxProfile();
        var entry = new GameEntry { Name = name, Executable = executable, ProfileId = profile.Id };
        _settings.Games.Add(entry);
        Games.Add(new GameRowViewModel(this, entry));
        Message = $"« {name} » ajouté avec le profil « {profile.Name} ».";
        if (first)
        {
            // the mode is only useful while PadForge runs; both options stay visible in this panel
            KeepRunning = true;
            StartWithWindows = true;
            Message += " PadForge démarrera avec Windows, en arrière-plan (modifiable ci-dessous).";
        }
        OnGamesChanged();
    }

    internal void Remove(GameRowViewModel row)
    {
        Games.Remove(row);
        _settings.Games.Remove(row.Entry);
        Message = $"« {row.Name} » retiré.";
        OnGamesChanged();
    }

    private void Browse()
    {
        var dialog = new OpenFileDialog { Title = "Choisir l'exécutable du jeu", Filter = "Programmes (*.exe)|*.exe" };
        if (dialog.ShowDialog() != true) return;
        Add(Path.GetFileNameWithoutExtension(dialog.FileName), Path.GetFileName(dialog.FileName));
    }

    public void RefreshPrograms()
    {
        var chosen = SelectedProgram?.Executable;
        Programs.Clear();
        try
        {
            foreach (var p in RunningPrograms.WithWindow()) Programs.Add(p);
        }
        catch (Win32Exception ex)
        {
            Message = "Impossible de lister les programmes ouverts : " + ex.Message;
        }
        SelectedProgram = Programs.FirstOrDefault(p => p.Executable == chosen);
    }

    internal void OnGamesChanged()
    {
        _host.SaveSettings();
        OnPropertyChanged(nameof(HasNoGame));
        OnPropertyChanged(nameof(CanAddGta));
        UpdateWatching();
        UpdateStatus();
    }

    // ------------------------------------------------------------------ watching

    /// <summary>Polls only when there is something to watch (or a game to leave).</summary>
    private void UpdateWatching()
    {
        _watching = !_disposed && (_tracker.ActiveGame is not null || (_settings.Enabled && _settings.Games.Any(g => g.Enabled)));
        if (_watching) _timer.Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan);
    }

    private void Poll()
    {
        if (!_watching) return;
        try
        {
            var running = RunningPrograms.ExecutableNames();
            _dispatcher.BeginInvoke(() => Evaluate(running));
        }
        catch (Win32Exception)
        {
            // transient snapshot failure: next tick
        }
        if (_disposed) return;
        try
        {
            _timer.Change(PollInterval, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
            // closing
        }
    }

    private void Evaluate(IReadOnlySet<string> running)
    {
        if (_disposed) return;
        foreach (var row in Games) row.IsRunning = running.Contains(row.Executable);
        var before = _tracker.ActiveGame;
        var action = _tracker.Update(_settings, running, _host.Selected?.Id, _host.IsSuspended, id => Profiles.Any(p => p.Id == id));
        if (!action.IsNone) _host.ApplyGameMode(action);
        if (before?.Id != _tracker.ActiveGame?.Id)
        {
            App.Log(_tracker.ActiveGame is { } g ? $"Mode Jeux : {g.Executable} détecté." : $"Mode Jeux : {before!.Executable} fermé.");
            UpdateWatching();
        }
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        Status = !_settings.Enabled ? "Détection coupée."
            : ActiveGame is { } g ? $"{g.Name} est lancé : profil « {Games.FirstOrDefault(r => r.Entry.Id == g.Id)?.Profile?.Name} » activé."
            : Games.Count == 0 ? "Aucun jeu dans la liste."
            : "En attente d'un jeu de la liste.";
        OnPropertyChanged(nameof(BadgeText));
        OnPropertyChanged(nameof(IsPlaying));
    }

    public void Dispose()
    {
        _disposed = true;
        _watching = false;
        _timer.Dispose();
    }
}
