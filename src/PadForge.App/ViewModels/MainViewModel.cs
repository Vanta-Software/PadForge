using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using PadForge.Core.Engine;
using PadForge.Core.Model;
using PadForge.Core.Storage;
using PadForge.Windows;

namespace PadForge.App.ViewModels;

/// <summary>Tabs of the mappings table.</summary>
public enum EditMode { Keyboard, Pad, PadToPad, Macros, Colors, Wheel }

/// <summary>A light bar colour offered in the "Couleur" tab.</summary>
public sealed record Swatch(string? Value, string Name, string Fill);

/// <summary>
/// Main screen. The profile selected in the list is the active one (the one the engine runs);
/// "Suspendre" pauses it. The table shows either keyboard/mouse sources or pad sources.
/// </summary>
public sealed class MainViewModel : ObservableObject, IGameModeHost, IDisposable
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    private readonly ProfileStore _store;
    private readonly RemapHost _host;
    private readonly Dispatcher _dispatcher;
    private readonly AppSettings _settings;
    private readonly DispatcherTimer _refresh;
    private readonly DispatcherTimer _saveTimer;
    private readonly HashSet<ProfileViewModel> _dirty = new();
    private DispatcherTimer? _captureTimeout;
    private Action? _cancelCaptureUi;
    private List<object?> _layout = new();

    private ProfileViewModel? _selected;
    private EditMode _mode;
    private bool _isSuspended;
    private bool _isSettingsOpen;
    private bool _isAdvancedOpen;
    private bool _isCapturingHotkey;
    private bool _settingsDirty;
    private string _statusMessage = "";

    private GamepadState _panelState;
    private bool _panelConnected;
    private string _panelStatus = "";
    private string _panelDetail = "";
    private bool _driverMissing;

    public MainViewModel(ProfileStore store, RemapHost host, StartupRegistration startup, Dispatcher dispatcher)
    {
        _store = store;
        _host = host;
        _dispatcher = dispatcher;

        _store.SeedDefaultsIfEmpty();
        _settings = _store.LoadSettings();

        var errors = new List<string>();
        Profiles = new ObservableCollection<ProfileViewModel>(_store.LoadProfiles(errors).Select(Wrap));
        if (errors.Count > 0) StatusMessage = "Profils ignorés (illisibles) : " + string.Join(" ; ", errors);

        _host.Engine.SetHotkey(_settings.ToggleHotkey);
        _host.Engine.SuspendedChanged += s => _dispatcher.BeginInvoke(() => IsSuspended = s);
        _host.Engine.SetSuspended(_settings.StartSuspended);
        _host.Engine.PadProfileSwitch = _settings.PadProfileSwitch;
        _host.Wheel = _settings.Wheel;
        _host.Engine.ProfileStepRequested += step => _dispatcher.BeginInvoke(() => StepProfile(step));
        _isSuspended = _settings.StartSuspended;

        _saveTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.Background, (_, _) => FlushSaves(), _dispatcher);
        _saveTimer.Stop();

        Updates = new UpdatesViewModel(_settings.Updates, SaveSettings,
            () => ((App)System.Windows.Application.Current).Quit(), _dispatcher);

        Selected = Profiles.FirstOrDefault(p => p.Id == _settings.ActiveProfileId) ?? Profiles.FirstOrDefault();

        _refresh = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => RefreshLive(), _dispatcher);
        _refresh.Start();

        NewProfileCommand = new RelayCommand(NewProfile);
        DuplicateProfileCommand = new RelayCommand(p => DuplicateProfile(p as ProfileViewModel ?? Selected));
        DeleteProfileCommand = new RelayCommand(p => DeleteProfile(p as ProfileViewModel ?? Selected));
        ImportProfileCommand = new RelayCommand(ImportProfile);
        ExportProfileCommand = new RelayCommand(ExportProfile, () => Selected is not null);
        BackupProfilesCommand = new RelayCommand(BackupProfiles, () => Profiles.Count > 0);
        ChooseBackgroundCommand = new RelayCommand(ChooseBackground);
        SelectWallpaperCommand = new RelayCommand(p => SetBackground(p as string));
        CalibrateWheelCommand = new RelayCommand(StepWheelCalibration);
        ToggleSuspendCommand = new RelayCommand(() => _host.Engine.ToggleSuspended(), () => Selected is not null);
        AddBindingCommand = new RelayCommand(AddBinding, () => Selected is not null);
        AddStickGroupCommand = new RelayCommand(AddStickGroup, () => Selected is not null);
        AddMouseStickCommand = new RelayCommand(() => { if (Selected is not null) { ShiftLayer = false; Selected.MouseStickEnabled = true; } },
            () => Selected is { MouseStickEnabled: false });
        AddPadMouseCommand = new RelayCommand(() =>
        {
            if (Selected is not { } vm) return;
            ShiftLayer = false;
            vm.PadMouseEnabled = true;
            Mode = EditMode.Pad;
            StatusMessage = "Le stick de la manette déplace maintenant la souris : réglez la vitesse ci-dessous.";
        }, () => Selected is { PadMouseEnabled: false });
        ChooseShiftCommand = new RelayCommand(ChooseShift, () => Selected is not null);
        ClearShiftCommand = new RelayCommand(ClearShift, () => Selected is { Shift: not null });
        SetLightCommand = new RelayCommand(p => { if (Selected is { } vm) { vm.LightColor = p as string; FlushSaves(); } });
        OpenSettingsCommand = new RelayCommand(() => IsSettingsOpen = true);
        CloseSettingsCommand = new RelayCommand(() => { IsSettingsOpen = false; IsCapturingHotkey = false; });
        RecordMacroCommand = new RelayCommand(p => { if (p is MappingViewModel m) RecordMacro(m); });
        ToggleAdvancedCommand = new RelayCommand(() => IsAdvancedOpen = !IsAdvancedOpen);
        RetryPadCommand = new RelayCommand(() => _host.RetryVirtualPad());
        ElevateCommand = new RelayCommand(App.RestartAsAdministrator);
        InstallDriverCommand = new RelayCommand(InstallDriver);
        InstallHidHideCommand = new RelayCommand(() => _ = InstallHidHideAsync(), () => !_installingHidHide);
        OpenDataFolderCommand = new RelayCommand(() => OpenFolder(_store.RootDirectory));
        CaptureHotkeyCommand = new RelayCommand(() => IsCapturingHotkey = true);

        GameMode = new GameModeViewModel(_settings.GameMode, this, startup, _dispatcher);
    }

    // ------------------------------------------------------------------ bindable state

    public ObservableCollection<ProfileViewModel> Profiles { get; }

    public ObservableCollection<RowViewModel> Rows { get; } = new();

    public UpdatesViewModel Updates { get; }

    /// <summary>Automatic activation of a profile while a game runs.</summary>
    public GameModeViewModel GameMode { get; }
    private bool _applyingGameMode;

    void IGameModeHost.SaveSettings() => SaveSettings();

    /// <summary>The profile changed without a click in the window (controller or game).</summary>
    public event Action<string>? ProfileSwitched;

    void IGameModeHost.ApplyGameMode(GameModeAction action)
    {
        _applyingGameMode = true;
        try
        {
            if (action.SelectProfile is { } id && Profiles.FirstOrDefault(p => p.Id == id) is { } profile)
            {
                Selected = profile;
                ProfileSwitched?.Invoke(profile.Name);
            }
        }
        finally
        {
            _applyingGameMode = false;
        }
        if (action.SetSuspended is { } suspended) _host.Engine.SetSuspended(suspended);
    }

    ProfileViewModel IGameModeHost.GetOrCreateXboxProfile()
    {
        static bool Fits(ProfileViewModel p) => p.PadToPadEnabled && p.VirtualPad == VirtualPadType.Xbox360;
        if (Selected is { } current && Fits(current)) return current;
        if (Profiles.FirstOrDefault(Fits) is { } existing) return existing;
        var created = Wrap(DefaultProfiles.PadToXbox());
        Profiles.Add(created);
        _store.SaveProfile(created.ToModel());
        return created;
    }

    /// <summary>Hidden in the notification area: stop refreshing the live view (the engine keeps running).</summary>
    /// <summary>True the first time a version is opened: the test warning is shown once per version.</summary>
    public bool TakeTestWarning()
    {
        var version = Updater.RunningVersion.ToString(3);
        if (_settings.WarnedVersion == version) return false;
        _settings.WarnedVersion = version;
        SaveSettings();
        return true;
    }

    public void SetWindowVisible(bool visible)
    {
        if (visible) _refresh.Start();
        else _refresh.Stop();
    }

    public bool HidHideInstalled => HidHideDevice.IsInstalled();

    /// <summary>State of the "hide the physical pad" option, empty when the active profile does not use it.</summary>
    public string HidingText { get => _hidingText; private set => SetField(ref _hidingText, value); }
    private string _hidingText = "";

    /// <summary>Selected profile = active profile.</summary>
    public ProfileViewModel? Selected
    {
        get => _selected;
        set
        {
            if (value == _selected) return;
            CancelCapture();
            FlushSaves();
            _selected = value;
            ShiftLayer = false;
            foreach (var p in Profiles) p.IsActive = p == value;
            _host.ApplyProfile(value?.ToModel());
            if (value is not null) SyncPhysicalPadOptions(_host.Physical);
            if (!_applyingGameMode) // a game's profile is temporary: the next start opens the user's own choice
            {
                _settings.ActiveProfileId = value?.Id;
                SaveSettings();
            }
            // open the tab that matches the profile's main use
            if (value is not null)
            {
                var padSource = value.Mappings.Any(m => m.Source.Type == BindingType.Pad);
                var keyboardMacrosOnly = !value.UsesVirtualPad && !value.PadMouseEnabled && !padSource && value.Mappings.Any(IsKeyboardMacro);
                Mode = keyboardMacrosOnly ? EditMode.Macros
                    : value.PadToPadEnabled || value.Mappings.Any(m => m.Source.Type == BindingType.Pad && m.Target.Type == BindingType.Pad)
                    ? EditMode.PadToPad
                    : !value.UsesVirtualPad && (value.PadMouseEnabled || padSource) ? EditMode.Pad : EditMode.Keyboard;
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(OutputHeader));
            RefreshShift();
            RebuildRows(force: true);
        }
    }

    /// <summary>Tab of the mappings table.</summary>
    public EditMode Mode
    {
        get => _mode;
        set
        {
            if (!SetField(ref _mode, value)) return;
            OnPropertyChanged(nameof(IsKeyboardMode));
            OnPropertyChanged(nameof(IsPadMode));
            OnPropertyChanged(nameof(IsPadToPadMode));
            OnPropertyChanged(nameof(IsMacroMode));
            OnPropertyChanged(nameof(IsColorMode));
            OnPropertyChanged(nameof(IsWheelMode));
            OnPropertyChanged(nameof(IsFullPage));
            OnPropertyChanged(nameof(ReadsPhysicalPad));
            OnPropertyChanged(nameof(EmulatesPad));
            OnPropertyChanged(nameof(PanelTitle));
            OnPropertyChanged(nameof(OutputHeader));
            OnPropertyChanged(nameof(InputHeader));
            RebuildRows(force: true);
            RefreshLive();
        }
    }

    // radio buttons: only "checked" changes the mode (the unchecked one must not reset it)
    public bool IsKeyboardMode { get => _mode == EditMode.Keyboard; set { if (value) Mode = EditMode.Keyboard; } }
    public bool IsPadMode { get => _mode == EditMode.Pad; set { if (value) Mode = EditMode.Pad; } }
    public bool IsPadToPadMode { get => _mode == EditMode.PadToPad; set { if (value) Mode = EditMode.PadToPad; } }

    public bool IsMacroMode { get => _mode == EditMode.Macros; set { if (value) Mode = EditMode.Macros; } }

    public bool IsColorMode { get => _mode == EditMode.Colors; set { if (value) Mode = EditMode.Colors; } }
    public bool IsWheelMode { get => _mode == EditMode.Wheel; set { if (value) Mode = EditMode.Wheel; } }
    /// <summary>Tabs without the mappings table and the pad panel.</summary>
    public bool IsFullPage => _mode is EditMode.Colors or EditMode.Wheel;

    // live wheel, as the game receives it
    public double WheelSteer { get => _wheelSteer; private set => SetField(ref _wheelSteer, value); }
    private double _wheelSteer;
    public double WheelGas { get => _wheelGas; private set => SetField(ref _wheelGas, value); }
    private double _wheelGas;
    public double WheelBrake { get => _wheelBrake; private set => SetField(ref _wheelBrake, value); }
    private double _wheelBrake;

    // ---- "Couleur" tab: light bar and drawings of the real and the virtual controller
    public IReadOnlyList<Swatch> Swatches { get; } = new[]
    {
        new Swatch(null, "Ne pas changer", "#00000000"), new Swatch("#FFFFFF", "Blanc", "#FFFFFF"),
        new Swatch("#FF0000", "Rouge", "#FF0000"), new Swatch("#FF6A00", "Orange", "#FF6A00"),
        new Swatch("#FFD000", "Jaune", "#FFD000"), new Swatch("#00FF40", "Vert", "#00FF40"),
        new Swatch("#00E5FF", "Cyan", "#00E5FF"), new Swatch("#0040FF", "Bleu", "#0040FF"),
        new Swatch("#8000FF", "Violet", "#8000FF"), new Swatch("#FF0090", "Rose", "#FF0090"),
    };

    public ICommand SetLightCommand { get; }

    public GamepadState RealState { get => _realState; private set => SetField(ref _realState, value); }
    private GamepadState _realState;
    public bool RealConnected { get => _realConnected; private set => SetField(ref _realConnected, value); }
    private bool _realConnected;
    public PadFamily RealFamily { get => _realFamily; private set => SetField(ref _realFamily, value); }
    private PadFamily _realFamily;
    public string? RealColorCode { get => _realColorCode; private set => SetField(ref _realColorCode, value); }
    private string? _realColorCode;
    public string RealText { get => _realText; private set => SetField(ref _realText, value); }
    private string _realText = "";

    public GamepadState VirtualState { get => _virtualState; private set => SetField(ref _virtualState, value); }
    private GamepadState _virtualState;
    public bool VirtualConnected { get => _virtualConnected; private set => SetField(ref _virtualConnected, value); }
    private bool _virtualConnected;
    public PadFamily VirtualFamily { get => _virtualFamily; private set => SetField(ref _virtualFamily, value); }
    private PadFamily _virtualFamily;
    public string VirtualText { get => _virtualText; private set => SetField(ref _virtualText, value); }
    private string _virtualText = "";

    private void RefreshPreviews(PhysicalPadsSnapshot physical)
    {
        // the profile's controller, otherwise preferably a PlayStation one
        var pad = physical.SelectedKey is not null
            ? physical.Selected
            : physical.Pads.FirstOrDefault(p => p.ColorCode is not null)
              ?? physical.Pads.FirstOrDefault(p => p.Family == PadFamily.PlayStation) ?? physical.Pads.FirstOrDefault();
        RealConnected = pad is not null;
        RealState = pad?.State ?? GamepadState.Neutral;
        RealFamily = pad?.Family ?? PadFamily.PlayStation;
        RealColorCode = pad?.ColorCode;
        RealText = pad is null ? "Aucune manette branchée."
            : DualSense.Edition(pad.ColorCode) is { } edition ? $"{pad.Name} · édition {edition.Name}"
            : pad.Family == PadFamily.PlayStation ? $"{pad.Name} · édition non reconnue : dessin neutre."
            : IsColorMode ? $"{pad.Name} · la couleur ne se règle que sur les manettes PlayStation."
            : pad.Name;
        if (pad?.Battery is { } battery) RealText += " · " + battery.Text;

        var wheel = physical.Pads.FirstOrDefault(p => p.WheelAxes is not null);
        WheelConnected = wheel is not null;
        _wheelAxes = wheel?.WheelAxes;
        WheelText = wheel is null ? "Aucun volant détecté. Branchez-le, avec le logiciel de son fabricant (G HUB pour Logitech)."
            : $"{wheel.Name} détecté.";
        WheelSteer = (wheel?.State.LeftX ?? 0) * 100 / 32767;
        WheelGas = (wheel?.State.RightTrigger ?? 0) * 100 / 255;
        WheelBrake = (wheel?.State.LeftTrigger ?? 0) * 100 / 255;

        GyroText = pad is null ? "Branchez une manette avec un gyroscope."
            : pad.HasGyro ? $"Gyroscope détecté sur {pad.Name}."
            : $"{pad.Name} n'a pas de gyroscope lisible.";

        var type = Selected?.VirtualPad ?? VirtualPadType.Xbox360;
        VirtualConnected = _host.PadStatus == VirtualPadStatus.Connected;
        VirtualState = _host.VirtualOutput;
        VirtualFamily = PadControlInfo.FamilyOf(type);
        VirtualText = ViGEmVirtualPad.DisplayName(type)
            + (VirtualConnected ? " · connectée" : " · inactive pour ce profil");
    }

    /// <summary>A keyboard key or mouse button playing a macro that is not aimed at the virtual pad: the "Macros clavier" tab.</summary>
    private static bool IsKeyboardMacro(MappingViewModel m) =>
        m.IsMacro && m.Source.Type != BindingType.Pad && m.Target.Type != BindingType.Pad;

    /// <summary>The right panel offers the physical controller choice.</summary>
    public bool ReadsPhysicalPad => _mode != EditMode.Keyboard;

    /// <summary>The right panel offers the virtual controller type.</summary>
    public bool EmulatesPad => _mode != EditMode.Pad;

    // ---- Shift layer: the table shows one layer at a time
    private bool _shiftLayer;

    public bool ShiftLayer
    {
        get => _shiftLayer;
        private set
        {
            if (!SetField(ref _shiftLayer, value)) return;
            OnPropertyChanged(nameof(IsBaseLayer));
            OnPropertyChanged(nameof(IsShiftLayer));
            RebuildRows(force: true);
        }
    }

    public bool IsBaseLayer { get => !_shiftLayer; set { if (value) ShiftLayer = false; } }
    public bool IsShiftLayer { get => _shiftLayer; set { if (value) ShiftLayer = true; } }
    public bool HasShift => Selected?.Shift is not null;
    public string ShiftLabel => Selected?.Shift is { } shift ? BindingOptions.Label(shift, Selected.SourceFamily) : "Choisir un bouton…";

    private void RefreshShift()
    {
        if (!HasShift) ShiftLayer = false;
        OnPropertyChanged(nameof(HasShift));
        OnPropertyChanged(nameof(ShiftLabel));
    }

    private void ChooseShift()
    {
        if (Selected is not { } vm) return;
        StartCapture("Appuyez sur la touche, le clic ou le bouton qui servira de Shift…", null, binding =>
        {
            vm.Shift = binding;
            StatusMessage = $"Maintenez « {BindingOptions.Label(binding, vm.SourceFamily)} » pour utiliser la couche Shift.";
        });
    }

    private void ClearShift()
    {
        if (Selected is not { } vm) return;
        vm.Shift = null;
        StatusMessage = "Shift retiré : les liaisons de la couche Shift sont conservées mais inactives.";
    }

    public string InputHeader => _mode switch
    {
        EditMode.PadToPad => "Manette physique",
        EditMode.Macros => "Touche ou clic",
        _ => "Entrée",
    };

    public string OutputHeader => _mode == EditMode.Macros ? "Ce qui est joué"
        : _mode == EditMode.Pad ? "Sortie clavier et souris"
        : "Sortie " + ViGEmVirtualPad.DisplayName(Selected?.VirtualPad ?? VirtualPadType.Xbox360);

    // ---- controller choice (right panel)
    public IReadOnlyList<Choice> VirtualPadTypes => BindingOptions.VirtualPadTypes;

    /// <summary>"Toutes les manettes" + connected controllers (+ the profile's controller when unplugged).</summary>
    public ObservableCollection<PadChoice> PhysicalPadOptions { get; } = new() { new PadChoice("", AllPadsLabel) };
    private bool _syncingPads;

    /// <summary>Keeps the controller list in step with the connected pads, without disturbing the selection.</summary>
    private void SyncPhysicalPadOptions(PhysicalPadsSnapshot physical)
    {
        var wanted = new List<(string Key, string Label)>();
        foreach (var pad in physical.Pads) wanted.Add((pad.Key, pad.Name));
        var chosen = Selected?.PhysicalPadChoice ?? "";
        if (chosen.Length > 0 && wanted.All(w => w.Key != chosen))
            wanted.Add((chosen, (Selected!.PhysicalPadName ?? "Manette enregistrée") + " (débranchée)"));

        for (var i = PhysicalPadOptions.Count - 1; i >= 1; i--)
        {
            if (wanted.All(w => w.Key != PhysicalPadOptions[i].Value)) PhysicalPadOptions.RemoveAt(i);
        }
        var addedChosen = false;
        foreach (var (key, label) in wanted)
        {
            var existing = PhysicalPadOptions.FirstOrDefault(o => o.Value == key);
            if (existing is not null)
            {
                existing.Label = label;
                continue;
            }
            PhysicalPadOptions.Add(new PadChoice(key, label));
            addedChosen |= key == chosen;
        }
        if (addedChosen && Selected is { } vm)
        {
            _syncingPads = true;
            vm.RefreshPhysicalPadChoice();
            _syncingPads = false;
        }
    }

    private const string AllPadsLabel = "Toutes les manettes (entrées combinées)";

    /// <summary>Family used to draw the pad of the right panel.</summary>


    public bool IsSuspended
    {
        get => _isSuspended;
        private set
        {
            if (SetField(ref _isSuspended, value)) OnPropertyChanged(nameof(SuspendLabel));
        }
    }

    public string SuspendLabel => (IsSuspended ? "Reprendre · " : "Suspendre · ") + HotkeyText;

    public string HotkeyText => _settings.ToggleHotkey.ToString();

    public bool IsSettingsOpen { get => _isSettingsOpen; set => SetField(ref _isSettingsOpen, value); }
    public bool IsAdvancedOpen { get => _isAdvancedOpen; set => SetField(ref _isAdvancedOpen, value); }
    public bool IsCapturingHotkey { get => _isCapturingHotkey; set => SetField(ref _isCapturingHotkey, value); }

    public bool PadProfileSwitch
    {
        get => _settings.PadProfileSwitch;
        set
        {
            if (_settings.PadProfileSwitch == value) return;
            _settings.PadProfileSwitch = value;
            _host.Engine.PadProfileSwitch = value;
            SaveSettings();
            OnPropertyChanged();
        }
    }

    // ---- steering wheel
    public bool WheelConnected { get => _wheelConnected; private set => SetField(ref _wheelConnected, value); }
    private bool _wheelConnected;
    public string WheelText { get => _wheelText; private set => SetField(ref _wheelText, value); }
    private string _wheelText = "";
    private short[]? _wheelAxes;

    private void SetWheel(WheelSettings wheel)
    {
        _settings.Wheel = wheel.Normalize();
        _host.Wheel = _settings.Wheel;
        QueueSettingsSave();
    }

    public int WheelDegrees
    {
        get => _settings.Wheel.Degrees;
        set { SetWheel(_settings.Wheel with { Degrees = value }); OnPropertyChanged(); }
    }

    public double WheelAntiDeadzone
    {
        get => _settings.Wheel.AntiDeadzone;
        set { SetWheel(_settings.Wheel with { AntiDeadzone = Math.Round(value, 2) }); OnPropertyChanged(); }
    }

    public ICommand CalibrateWheelCommand { get; }

    private static readonly string[] WheelSteps =
    {
        "",
        "1/4 : appuyez une fois sur chaque pédale, lâchez tout, volant droit. Puis « Suivant ».",
        "2/4 : tournez le volant à fond à DROITE, gardez-le, puis « Suivant ».",
        "3/4 : remettez-le droit, enfoncez l'ACCÉLÉRATEUR à fond, puis « Suivant ».",
        "4/4 : enfoncez le FREIN à fond, puis « Terminer ».",
    };

    private int _wheelStep;
    private short[] _wheelRest = Array.Empty<short>();
    private WheelSettings _wheelDraft = new();

    public string WheelStepText { get => _wheelStepText; private set => SetField(ref _wheelStepText, value); }
    private string _wheelStepText = "";
    public string WheelButtonText => _wheelStep switch { 0 => "Calibrer le volant", 4 => "Terminer", _ => "Suivant" };

    /// <summary>Records one step; a step where nothing moved is asked again.</summary>
    private void StepWheelCalibration()
    {
        if (_wheelAxes is not { } axes)
        {
            EndWheelCalibration("Aucun volant détecté.");
            return;
        }
        if (_wheelStep == 0) _wheelDraft = _settings.Wheel;
        else if (_wheelStep == 1) _wheelRest = axes;
        else
        {
            var moved = WheelSettings.MovedAxis(_wheelRest, axes);
            if (moved < 0)
            {
                WheelStepText = "Rien n'a bougé assez loin. " + WheelSteps[_wheelStep];
                return;
            }
            var pedal = new PedalAxis(moved, _wheelRest[moved], axes[moved]);
            _wheelDraft = _wheelStep switch
            {
                2 => _wheelDraft with { SteerAxis = moved, SteerInverted = axes[moved] < _wheelRest[moved] },
                3 => _wheelDraft with { Gas = pedal },
                _ => _wheelDraft with { Brake = pedal },
            };
        }
        if (_wheelStep == 4)
        {
            SetWheel(_wheelDraft);
            EndWheelCalibration("Volant calibré.");
            return;
        }
        _wheelStep++;
        WheelStepText = WheelSteps[_wheelStep];
        OnPropertyChanged(nameof(WheelButtonText));
    }

    private void EndWheelCalibration(string message)
    {
        _wheelStep = 0;
        WheelStepText = message;
        OnPropertyChanged(nameof(WheelButtonText));
    }

    public string GyroText { get => _gyroText; private set => SetField(ref _gyroText, value); }
    private string _gyroText = "";

    public bool StartSuspended
    {
        get => _settings.StartSuspended;
        set
        {
            if (_settings.StartSuspended == value) return;
            _settings.StartSuspended = value;
            SaveSettings();
            OnPropertyChanged();
        }
    }

    // ---- background animation (UI thread only; never touches the remapping engine)
    public bool AnimationEnabled
    {
        get => _settings.Animation.Enabled;
        set
        {
            if (_settings.Animation.Enabled == value) return;
            _settings.Animation.Enabled = value;
            SaveSettings();
            OnPropertyChanged();
        }
    }

    private static readonly (string Id, string Label)[] Presets =
    {
        ("boucle", "Boucle"), ("circuit", "Circuit"), ("neon-rouge", "Néon rouge"),
        ("neon-violet", "Néon violet"), ("neon-orange", "Néon orange"), ("neon-bleu", "Néon bleu"),
    };

    private const string PresetPrefix = "preset:";

    private static string PresetPath(string id) => Path.Combine(AppContext.BaseDirectory, "Assets", "Backgrounds", id + ".jpg");

    private string BackgroundPath(string image) => image.StartsWith(PresetPrefix, StringComparison.Ordinal)
        ? PresetPath(Path.GetFileName(image[PresetPrefix.Length..]))
        : Path.Combine(_store.RootDirectory, Path.GetFileName(image));

    /// <summary>Full path of the background picture, or null for the ribbons.</summary>
    public string? BackgroundImage => _settings.Animation.Image is { } image ? BackgroundPath(image) : null;

    /// <summary>The user's own picture stays still; only the wallpapers of the app ripple.</summary>
    public bool BackgroundIsStill => _settings.Animation.Image is { } image && !image.StartsWith(PresetPrefix, StringComparison.Ordinal);

    /// <summary>The wallpapers offered in the settings.</summary>
    public IReadOnlyList<Wallpaper> Wallpapers
    {
        get
        {
            var selected = _settings.Animation.Image;
            Wallpaper Offer(string? image, string label) => new(image, label, image == selected,
                image is null ? Controls.LightWavesBackground.DrawRibbons(220) : Controls.LightWavesBackground.TryLoad(BackgroundPath(image), 220));
            var list = new List<Wallpaper> { Offer(null, "Rubans") };
            list.AddRange(Presets.Select(p => Offer(PresetPrefix + p.Id, p.Label)));
            if (_settings.Animation.CustomImage is { } own) list.Add(Offer(own, "Mon image"));
            return list;
        }
    }

    public ICommand SelectWallpaperCommand { get; }
    public ICommand ChooseBackgroundCommand { get; }

    private void ChooseBackground()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choisir un fond d'écran",
            Filter = "Images (*.jpg;*.jpeg;*.png;*.bmp)|*.jpg;*.jpeg;*.png;*.bmp",
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            if (Controls.LightWavesBackground.TryLoad(dialog.FileName) is null) throw new InvalidDataException("Ce fichier n'est pas une image lisible.");
            // a copy, so that moving the original changes nothing; a new name, so that the window reloads it
            var name = $"background-{DateTime.Now.Ticks}{Path.GetExtension(dialog.FileName).ToLowerInvariant()}";
            File.Copy(dialog.FileName, Path.Combine(_store.RootDirectory, name));
            var old = _settings.Animation.CustomImage;
            _settings.Animation.CustomImage = name;
            SetBackground(name);
            // only ever a copy made above
            if (old is not null && Path.GetFileName(old).StartsWith("background-", StringComparison.Ordinal))
                File.Delete(Path.Combine(_store.RootDirectory, Path.GetFileName(old)));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            MessageBox.Show("Fond d'écran inchangé :\n" + ex.Message, "PadForge", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void SetBackground(string? image)
    {
        _settings.Animation.Image = image;
        SaveSettings();
        OnPropertyChanged(nameof(BackgroundImage));
        OnPropertyChanged(nameof(BackgroundIsStill));
        OnPropertyChanged(nameof(Wallpapers));
    }

    public double AnimationSpeed
    {
        get => _settings.Animation.Speed;
        set
        {
            value = Math.Round(Math.Clamp(value, 0.25, 2.0), 2);
            if (_settings.Animation.Speed == value) return;
            _settings.Animation.Speed = value;
            QueueSettingsSave();
            OnPropertyChanged();
        }
    }

    public double AnimationBrightness
    {
        get => _settings.Animation.Brightness;
        set
        {
            value = Math.Round(Math.Clamp(value, 0.2, 1.5), 2);
            if (_settings.Animation.Brightness == value) return;
            _settings.Animation.Brightness = value;
            QueueSettingsSave();
            OnPropertyChanged();
        }
    }

    private void QueueSettingsSave()
    {
        _settingsDirty = true;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    public string StatusMessage { get => _statusMessage; set => SetField(ref _statusMessage, value); }

    // ---- right panel (virtual pad in keyboard mode, physical pad in pad mode)
    public string PanelTitle => Mode == EditMode.Pad ? "Manette physique" : "Manette virtuelle";
    public GamepadState PanelState { get => _panelState; private set => SetField(ref _panelState, value); }
    public bool PanelConnected { get => _panelConnected; private set => SetField(ref _panelConnected, value); }
    public string PanelStatus { get => _panelStatus; private set => SetField(ref _panelStatus, value); }
    public string PanelDetail { get => _panelDetail; private set => SetField(ref _panelDetail, value); }
    public bool DriverMissing { get => _driverMissing; private set => SetField(ref _driverMissing, value); }

    public double LeftX => PanelState.LeftX / 32767.0;
    public double LeftY => PanelState.LeftY / 32767.0;
    public double RightX => PanelState.RightX / 32767.0;
    public double RightY => PanelState.RightY / 32767.0;
    public string LeftText => $"X : {LeftX.ToString("0.00", Fr)}     Y : {LeftY.ToString("0.00", Fr)}";
    public string RightText => $"X : {RightX.ToString("0.00", Fr)}     Y : {RightY.ToString("0.00", Fr)}";

    public bool DriverInstalled => DriverInfo.IsViGEmBusInstalled();
    public string DataFolder => _store.RootDirectory;

    public ICommand NewProfileCommand { get; }
    public ICommand DuplicateProfileCommand { get; }
    public ICommand DeleteProfileCommand { get; }
    public ICommand ImportProfileCommand { get; }
    public ICommand ExportProfileCommand { get; }
    public ICommand ToggleSuspendCommand { get; }
    public ICommand BackupProfilesCommand { get; }
    public ICommand AddBindingCommand { get; }
    public ICommand AddStickGroupCommand { get; }
    public ICommand AddMouseStickCommand { get; }
    public ICommand AddPadMouseCommand { get; }
    public ICommand ChooseShiftCommand { get; }
    public ICommand ClearShiftCommand { get; }
    public ICommand OpenSettingsCommand { get; }
    public ICommand CloseSettingsCommand { get; }
    public ICommand ToggleAdvancedCommand { get; }
    public ICommand RecordMacroCommand { get; }
    public ICommand RetryPadCommand { get; }
    public ICommand ElevateCommand { get; }
    public bool NeedsElevation { get => _needsElevation; private set => SetField(ref _needsElevation, value); }
    private bool _needsElevation;
    public ICommand InstallDriverCommand { get; }
    public ICommand InstallHidHideCommand { get; }
    public ICommand OpenDataFolderCommand { get; }
    public ICommand CaptureHotkeyCommand { get; }

    // ------------------------------------------------------------------ live state

    private void RefreshLive()
    {
        var physical = _host.Physical;
        SyncPhysicalPadOptions(physical);
        if (Selected is { } profile) profile.SourceFamily = physical.SelectedFamily;
        OnPropertyChanged(nameof(ShiftLabel));
        if (!IsMacroMode) RefreshPreviews(physical);
        var hiding = _host.Hiding;
        var gameView = DescribeHiding(hiding, physical);
        HidingText = Selected is { HidePhysicalPad: true } ? gameView : "";

        if (IsPadMode)
        {
            PanelState = physical.Merged;
            PanelConnected = physical.SelectedConnected;
            PanelStatus = PanelConnected ? "Connectée" : physical.SelectedKey is null ? "Aucune manette" : "Débranchée";
            var detail = physical.SelectedKey is not null
                ? physical.Selected is { } pad
                    ? $"{pad.Name} ({pad.Source}). Les autres manettes sont ignorées par ce profil. {gameView}"
                    : "La manette choisie pour ce profil n'est pas branchée."
                : physical.ConnectedCount switch
                {
                    0 => "Branchez une manette : Xbox, PlayStation, Switch ou générique (USB ou Bluetooth).",
                    1 => $"{physical.Pads[0].Name} ({physical.Pads[0].Source}). {gameView}",
                    var n => $"{n} manettes connectées : leurs entrées sont combinées. Choisissez-en une ci-dessus si besoin.",
                };
            if (_host.SdlError is { } sdl) detail += " " + sdl;
            PanelDetail = detail;
            DriverMissing = false;
            NeedsElevation = false;
        }
        else
        {
            var status = _host.PadStatus;
            PanelState = _host.VirtualOutput;
            PanelConnected = status == VirtualPadStatus.Connected;
            PanelStatus = status switch
            {
                VirtualPadStatus.Connected => IsSuspended ? "Suspendue" : "Connectée",
                VirtualPadStatus.Connecting => "Connexion…",
                VirtualPadStatus.DriverMissing => "Pilote manquant",
                VirtualPadStatus.ElevationRequired => "Droits requis",
                VirtualPadStatus.Error => "Erreur",
                _ => "Inactive",
            };
            var detail = status != VirtualPadStatus.Connected ? _host.PadMessage
                : _host.VirtualPadType == VirtualPadType.DualShock4
                    ? "Vue par les jeux comme une manette PlayStation 4 (HID), pas en XInput."
                    : "";
            if (Mode == EditMode.PadToPad && Selected is { PadToPadEnabled: true })
            {
                var source = physical.SelectedKey is not null
                    ? physical.Selected?.Name ?? "la manette choisie (débranchée)"
                    : physical.ConnectedCount switch { 0 => "aucune manette branchée", 1 => physical.Pads[0].Name, var n => $"{n} manettes combinées" };
                detail = ($"Recopie : {source}. {gameView} " + detail).Trim();
            }
            PanelDetail = detail;
            DriverMissing = status == VirtualPadStatus.DriverMissing;
            NeedsElevation = status == VirtualPadStatus.ElevationRequired;
        }
        OnPropertyChanged(nameof(LeftX));
        OnPropertyChanged(nameof(LeftY));
        OnPropertyChanged(nameof(RightX));
        OnPropertyChanged(nameof(RightY));
        OnPropertyChanged(nameof(LeftText));
        OnPropertyChanged(nameof(RightText));
    }

    private string DescribeHiding((PadHidingStatus Status, string Message) hiding, PhysicalPadsSnapshot physical)
    {
        const string visible = "Le jeu voit aussi la manette physique.";
        if (Selected is not { HidePhysicalPad: true }) return visible;
        var read = physical.SelectedKey is null ? physical.Pads : physical.Pads.Where(p => p.Key == physical.SelectedKey).ToList();
        return hiding.Status switch
        {
            PadHidingStatus.Error => "Masquage impossible : " + hiding.Message,
            PadHidingStatus.Hidden when read.Any(p => p.InstancePath is null) => "Les manettes Xbox ne peuvent pas être masquées : le jeu les voit encore.",
            PadHidingStatus.Hidden => "La vraie manette est masquée aux jeux.",
            _ when IsSuspended => "Remappage suspendu : la vraie manette est de nouveau visible.",
            _ when read.Count > 0 && read.All(p => p.InstancePath is null) => "Cette manette Xbox ne peut pas être masquée. " + visible,
            _ => visible,
        };
    }

    // ------------------------------------------------------------------ table rows

    private void RebuildRows(bool force)
    {
        var rows = BuildRows();
        var layout = rows.SelectMany(r => r.LayoutKeys).ToList();
        if (!force && layout.Count == _layout.Count && layout.Zip(_layout).All(p => Equals(p.First, p.Second))) return;
        _layout = layout;
        Rows.Clear();
        foreach (var row in rows) Rows.Add(row);
    }

    private List<RowViewModel> BuildRows()
    {
        var rows = new List<RowViewModel>();
        var vm = Selected;
        if (vm is null) return rows;

        var layer = vm.Mappings.Where(m => m.Shifted == ShiftLayer).ToList();

        if (Mode == EditMode.Pad)
        {
            if (vm.PadMouseEnabled && !ShiftLayer) rows.Add(new PadMouseRow(vm));
            foreach (var m in layer.Where(m => m.Source.Type == BindingType.Pad && m.Target.Type != BindingType.Pad))
                rows.Add(new BindingRow(m, BindingOptions.KeyboardMouseOutputs(vm.TargetFamily), CaptureForRow, RemoveRow));
            return rows;
        }

        if (Mode == EditMode.PadToPad)
        {
            if (!ShiftLayer) rows.Add(new PassthroughRow(vm));
            foreach (var m in layer.Where(m => m.Source.Type == BindingType.Pad && m.Target.Type == BindingType.Pad))
                rows.Add(new BindingRow(m, BindingOptions.PadOutputs(vm.TargetFamily), CaptureForRow, RemoveRow));
            return rows;
        }

        if (Mode == EditMode.Macros)
        {
            foreach (var m in layer.Where(IsKeyboardMacro))
                rows.Add(new BindingRow(m, BindingOptions.KeyboardMouseOutputs(vm.TargetFamily), CaptureForRow, RemoveRow));
            return rows;
        }

        var candidates = layer.Where(m => m.Source.Type != BindingType.Pad && !IsKeyboardMacro(m)).ToList();
        var used = new HashSet<MappingViewModel>();
        foreach (var side in new[] { StickSide.Left, StickSide.Right })
        {
            var slots = Enum.GetValues<StickDirection>().Select(dir => candidates.FirstOrDefault(m =>
                !used.Contains(m) && !m.IsMacro && m.TurboHz == 0 && m.Source.Type == BindingType.Key && m.Target.Type == BindingType.Pad &&
                PadControlInfo.AsStickDirection(m.Target.Pad!.Value) == (side, dir))).ToList();
            if (slots.All(s => s is null)) continue;
            foreach (var s in slots.Where(s => s is not null)) used.Add(s!);
            var slotVms = Enum.GetValues<StickDirection>()
                .Select((dir, i) => new KeySlotViewModel(dir, slots[i], slot => CaptureForSlot(side, slot))).ToList();
            rows.Add(new StickGroupRow(side, slotVms, RemoveGroup));
        }

        if (vm.MouseStickEnabled && !ShiftLayer) rows.Add(new MouseMoveRow(vm));

        foreach (var m in candidates.Where(m => !used.Contains(m)))
            rows.Add(new BindingRow(m, BindingOptions.PadOutputs(vm.TargetFamily), CaptureForRow, RemoveRow));
        return rows;
    }

    private void RemoveRow(BindingRow row) => Selected?.RemoveMappings(new[] { row.Mapping });

    private void RemoveGroup(StickGroupRow row) =>
        Selected?.RemoveMappings(row.Slots.Where(s => s.Mapping is not null).Select(s => s.Mapping!));

    private void AddStickGroup()
    {
        if (Selected is not { } vm) return;
        Mode = EditMode.Keyboard;
        var hasLeft = Rows.OfType<StickGroupRow>().Any(r => r.Side == StickSide.Left);
        var side = hasLeft ? StickSide.Right : StickSide.Left;
        var keys = side == StickSide.Left
            ? new[] { VirtualKey.Z, VirtualKey.Q, VirtualKey.S, VirtualKey.D }
            : new[] { VirtualKey.Up, VirtualKey.Left, VirtualKey.Down, VirtualKey.Right };
        foreach (var dir in Enum.GetValues<StickDirection>())
            vm.AddMapping(new Mapping(Binding.OfKey(keys[(int)dir]), Binding.OfPad(PadControlInfo.StickControl(side, dir))) { Shifted = ShiftLayer });
        StatusMessage = "Groupe directionnel ajouté : cliquez sur une touche pour la changer.";
    }

    /// <summary>"Ajouter une liaison": waits for the input first, then creates the row.</summary>
    private void AddBinding()
    {
        if (Selected is not { } vm) return;
        var macro = Mode == EditMode.Macros;
        var prompt = macro ? "Appuyez sur la touche ou le clic qui lancera la macro…" : "Appuyez sur la touche, le clic ou le bouton de manette à associer…";
        StartCapture(prompt, null, binding =>
        {
            if (macro)
            {
                if (binding.Type == BindingType.Pad)
                {
                    StatusMessage = "Cet onglet attend une touche ou un clic. Pour un bouton de manette, utilisez « Manette → Clavier ».";
                    return;
                }
                var key = Binding.OfKey(VirtualKey.E);
                vm.AddMapping(new Mapping(binding, key) { Shifted = ShiftLayer, Macro = new() { new MacroStep { Output = key } } });
                StatusMessage = $"Macro ajoutée sur « {BindingOptions.Label(binding)} » : réglez ses étapes.";
                return;
            }
            Binding target;
            if (binding.Type != BindingType.Pad)
            {
                target = Binding.OfPad(PadControl.A);
                Mode = EditMode.Keyboard;
            }
            else if (Mode == EditMode.PadToPad)
            {
                target = binding; // same control: the user then picks the new one in the list
            }
            else
            {
                target = Binding.OfKey(VirtualKey.E);
                Mode = EditMode.Pad;
            }
            vm.AddMapping(new Mapping(binding, target) { Shifted = ShiftLayer });
            StatusMessage = $"Liaison ajoutée pour « {BindingOptions.Label(binding)} » : choisissez la sortie.";
        });
    }

    private void CaptureForRow(BindingRow row)
    {
        row.Mapping.IsCapturing = true;
        StartCapture("Appuyez sur la nouvelle entrée…", () => row.Mapping.IsCapturing = false, binding =>
        {
            row.Mapping.IsCapturing = false;
            row.Mapping.Source = binding;
        });
    }

    private void CaptureForSlot(StickSide side, KeySlotViewModel slot)
    {
        slot.IsCapturing = true;
        StartCapture($"Appuyez sur la touche pour « {slot.DirectionName} »…", () => slot.IsCapturing = false, binding =>
        {
            slot.IsCapturing = false;
            if (slot.Mapping is { } m) m.Source = binding;
            else Selected?.AddMapping(new Mapping(binding, Binding.OfPad(PadControlInfo.StickControl(side, slot.Direction))) { Shifted = ShiftLayer });
        });
    }

    // ------------------------------------------------------------------ capture

    /// <summary>Replaces the steps of a macro by what the user plays, until Escape.</summary>
    private void RecordMacro(MappingViewModel mapping)
    {
        CancelCapture();
        var recorder = new MacroRecorder();
        var clock = Stopwatch.StartNew();
        void Finish()
        {
            if (_captureTimeout is null) return;
            _host.Engine.CancelCapture();
            EndCaptureTimer();
            var steps = recorder.Build(clock.Elapsed);
            if (steps.Count > 0) mapping.ReplaceSteps(steps);
            StatusMessage = steps.Count > 0 ? $"Macro enregistrée : {steps.Count} étape(s)." : "Rien n'a été enregistré : la macro n'a pas changé.";
        }
        StatusMessage = "Enregistrement : jouez la macro, puis appuyez sur Échap.";
        _captureTimeout = new DispatcherTimer(TimeSpan.FromSeconds(30), DispatcherPriority.Normal, (_, _) => Finish(), _dispatcher);
        _captureTimeout.Start();
        _host.Engine.BeginRecording(
            (input, down) =>
            {
                var at = clock.Elapsed; // timed here, on the thread that sees the input
                if (input.Key is { } key && !VirtualKeyInfo.Selectable.Contains(key)) return;
                _dispatcher.BeginInvoke(() => recorder.Add(input, down, at));
            },
            () => _dispatcher.BeginInvoke(Finish));
    }

    private void StepProfile(int step)
    {
        if (Profiles.Count < 2 || Selected is not { } current) return;
        Selected = Profiles[(Profiles.IndexOf(current) + step + Profiles.Count) % Profiles.Count];
        StatusMessage = $"Profil « {Selected!.Name} » choisi depuis la manette.";
        ProfileSwitched?.Invoke(Selected.Name);
    }

    private void StartCapture(string prompt, Action? onCancel, Action<Binding> onCaptured)
    {
        CancelCapture();
        _cancelCaptureUi = onCancel;
        StatusMessage = prompt + " (10 s)";
        _host.Engine.BeginCapture(binding => _dispatcher.BeginInvoke(() =>
        {
            EndCaptureTimer();
            _cancelCaptureUi = null;
            onCaptured(binding);
            if (StatusMessage.EndsWith("(10 s)")) StatusMessage = "";
        }));
        _captureTimeout = new DispatcherTimer(TimeSpan.FromSeconds(10), DispatcherPriority.Normal, (_, _) =>
        {
            CancelCapture();
            StatusMessage = "Détection annulée (délai dépassé).";
        }, _dispatcher);
        _captureTimeout.Start();
    }

    private void EndCaptureTimer()
    {
        _captureTimeout?.Stop();
        _captureTimeout = null;
    }

    private void CancelCapture()
    {
        if (_captureTimeout is null) return;
        _host.Engine.CancelCapture();
        EndCaptureTimer();
        _cancelCaptureUi?.Invoke();
        _cancelCaptureUi = null;
    }

    // ------------------------------------------------------------------ profiles

    private ProfileViewModel Wrap(Profile p)
    {
        var vm = new ProfileViewModel(p, OnProfileChanged);
        vm.PropertyChanged += (s, e) =>
        {
            if (s != Selected || _syncingPads) return;
            if (e.PropertyName is nameof(ProfileViewModel.VirtualPad) or nameof(ProfileViewModel.PhysicalPadChoice))
            {
                FlushSaves(); // apply the controller change right away
                if (e.PropertyName == nameof(ProfileViewModel.PhysicalPadChoice))
                    vm.PhysicalPadName = vm.PhysicalPadChoice.Length == 0 ? null
                        : PhysicalPadOptions.FirstOrDefault(o => o.Value == vm.PhysicalPadChoice)?.Label;
                OnPropertyChanged(nameof(OutputHeader));
                RebuildRows(force: true);
                RefreshLive();
            }
        };
        return vm;
    }

    private void OnProfileChanged(ProfileViewModel vm)
    {
        _dirty.Add(vm);
        _saveTimer.Stop();
        _saveTimer.Start();
        if (vm != Selected) return;
        RefreshShift();
        RebuildRows(force: false);
    }

    /// <summary>Writes pending edits to disk and reloads the active profile into the engine.</summary>
    public void FlushSaves()
    {
        _saveTimer.Stop();
        foreach (var vm in _dirty.ToList())
        {
            try
            {
                var model = vm.ToModel();
                _store.SaveProfile(model);
                if (vm == Selected) _host.ApplyProfile(model);
            }
            catch (Exception ex)
            {
                StatusMessage = $"Échec de l'enregistrement de « {vm.Name} » : {ex.Message}";
                App.Log(ex.ToString());
            }
        }
        _dirty.Clear();
        if (_settingsDirty) SaveSettings();
    }

    private void NewProfile()
    {
        var vm = Wrap(new Profile { Name = "Nouveau profil" });
        Profiles.Add(vm);
        _store.SaveProfile(vm.ToModel());
        Selected = vm;
        Mode = EditMode.Keyboard;
    }

    private void DuplicateProfile(ProfileViewModel? source)
    {
        if (source is null) return;
        FlushSaves();
        var copy = source.ToModel().Clone(newIdentity: true);
        copy.Name = source.Name + " (copie)";
        var vm = Wrap(copy);
        Profiles.Add(vm);
        _store.SaveProfile(copy);
        Selected = vm;
    }

    private void DeleteProfile(ProfileViewModel? vm)
    {
        if (vm is null) return;
        var answer = MessageBox.Show($"Supprimer le profil « {vm.Name} » ?", "PadForge",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        _dirty.Remove(vm);
        _store.DeleteProfile(vm.Id);
        var index = Profiles.IndexOf(vm);
        Profiles.Remove(vm);
        if (vm == Selected) Selected = Profiles.Count == 0 ? null : Profiles[Math.Min(index, Profiles.Count - 1)];
    }

    private void ImportProfile()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Importer un profil PadForge",
            Filter = "Profil PadForge (*.json)|*.json|Tous les fichiers|*.*",
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var (added, skipped) = ProfileStore.ImportAll(dialog.FileName, Profiles.Select(p => p.ToModel()));
            foreach (var profile in added)
            {
                var vm = Wrap(profile);
                Profiles.Add(vm);
                _store.SaveProfile(profile);
                if (added.Count == 1) Selected = vm;
            }
            StatusMessage = $"{added.Count} profil(s) importé(s)" + (skipped > 0 ? $", {skipped} déjà présent(s)." : ".");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            MessageBox.Show("Import impossible :\n" + ex.Message, "PadForge", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ExportProfile()
    {
        if (Selected is not { } vm) return;
        FlushSaves();
        var dialog = new SaveFileDialog
        {
            Title = "Exporter le profil",
            Filter = "Profil PadForge (*.json)|*.json",
            FileName = MakeFileName(vm.Name) + ".json",
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            ProfileStore.Export(vm.ToModel(), dialog.FileName);
            StatusMessage = $"Profil exporté vers {dialog.FileName}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show("Export impossible :\n" + ex.Message, "PadForge", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void BackupProfiles()
    {
        FlushSaves();
        var dialog = new SaveFileDialog
        {
            Title = "Sauvegarder tous les profils",
            Filter = "Sauvegarde PadForge (*.json)|*.json",
            FileName = $"PadForge-profils-{DateTime.Now:yyyy-MM-dd}.json",
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            ProfileStore.ExportAll(Profiles.Select(p => p.ToModel()), dialog.FileName);
            StatusMessage = $"{Profiles.Count} profil(s) sauvegardé(s) dans {dialog.FileName}. « Importer » les restaure.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show("Sauvegarde impossible :\n" + ex.Message, "PadForge", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static string MakeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return string.IsNullOrEmpty(clean) ? "profil" : clean;
    }

    // ------------------------------------------------------------------ settings

    /// <summary>Called by the window while <see cref="IsCapturingHotkey"/> is true.</summary>
    public void SetHotkey(Hotkey hotkey)
    {
        _settings.ToggleHotkey = hotkey;
        _host.Engine.SetHotkey(hotkey);
        SaveSettings();
        IsCapturingHotkey = false;
        OnPropertyChanged(nameof(HotkeyText));
        OnPropertyChanged(nameof(SuspendLabel));
        StatusMessage = "Nouveau raccourci de suspension : " + hotkey;
    }

    private void SaveSettings()
    {
        _settingsDirty = false;
        try
        {
            _store.SaveSettings(_settings);
        }
        catch (Exception ex)
        {
            StatusMessage = "Échec de l'enregistrement des paramètres : " + ex.Message;
        }
    }

    private bool _installingHidHide;

    /// <summary>Runs the official HidHide installer, with its own wizard; only ever started by the user.</summary>
    private async Task InstallHidHideAsync()
    {
        var setup = DriverInfo.BundledSetupPath(DriverInfo.HidHideSetupName);
        var answer = MessageBox.Show(
            "HidHide (Nefarius Software Solutions) est un pilote gratuit, signé, sous licence MIT. Il masque la vraie manette aux jeux.\n\n" +
            "Son installation demande les droits administrateur et un redémarrage du PC : enregistrez votre travail avant de continuer.\n\n" +
            (setup is null ? "Ouvrir la page officielle de téléchargement (GitHub) ?" : "Lancer l'installation ?"),
            "PadForge", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;
        if (setup is null)
        {
            Process.Start(new ProcessStartInfo(DriverInfo.HidHideReleaseUrl) { UseShellExecute = true });
            return;
        }
        _installingHidHide = true;
        try
        {
            using var p = Process.Start(new ProcessStartInfo(setup) { UseShellExecute = true, Verb = "runas" });
            if (p is not null) await p.WaitForExitAsync();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            StatusMessage = "Installation annulée.";
        }
        finally
        {
            _installingHidHide = false;
            OnPropertyChanged(nameof(HidHideInstalled));
            CommandManager.InvalidateRequerySuggested();
        }
        if (HidHideInstalled) StatusMessage = "HidHide est installé : redémarrez le PC pour l'activer.";
    }

    private void InstallDriver()
    {
        var setup = DriverInfo.BundledSetupPath(DriverInfo.BundledSetupName);
        if (setup is null)
        {
            if (MessageBox.Show("L'installateur de ViGEmBus n'est pas inclus dans cette copie de PadForge.\n" +
                                "Ouvrir la page officielle de téléchargement (GitHub) ?", "PadForge",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                Process.Start(new ProcessStartInfo(DriverInfo.OfficialReleaseUrl) { UseShellExecute = true });
            }
            return;
        }
        try
        {
            using var p = Process.Start(new ProcessStartInfo(setup) { UseShellExecute = true, Verb = "runas" });
            p?.WaitForExit();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            StatusMessage = "Installation annulée.";
            return;
        }
        OnPropertyChanged(nameof(DriverInstalled));
        _host.RetryVirtualPad();
    }

    private static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
    }

    public void Dispose()
    {
        _refresh.Stop();
        Updates.Dispose();
        GameMode.Dispose();
        CancelCapture();
        FlushSaves();
    }
}
