using System.Collections.ObjectModel;
using System.Windows.Input;
using PadForge.Core.Model;
using MouseButton = PadForge.Core.Model.MouseButton;

namespace PadForge.App.ViewModels;

public sealed record BindingOption(Binding Value, string Label)
{
    public override string ToString() => Label;
}

public sealed record StickOption(StickSide Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>Generic choice for combo boxes (virtual pad kind…).</summary>
public sealed record Choice(object Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>Entry of the physical controller list; the label changes in place (plugged / unplugged).</summary>
public sealed class PadChoice : ObservableObject
{
    private string _label;

    public PadChoice(string value, string label)
    {
        Value = value;
        _label = label;
    }

    public string Value { get; }

    public string Label { get => _label; set => SetField(ref _label, value); }

    public override string ToString() => Label;
}

public static class BindingOptions
{
    public static IReadOnlyList<StickOption> Sticks { get; } = new[]
    {
        new StickOption(StickSide.Right, "Stick droit"),
        new StickOption(StickSide.Left, "Stick gauche"),
    };

    private static IEnumerable<BindingOption> Pads(PadFamily family) => Enum.GetValues<PadControl>()
        .Select(c => new BindingOption(Binding.OfPad(c), PadControlInfo.DisplayName(c, family)));

    private static IEnumerable<BindingOption> Mice => Enum.GetValues<MouseButton>()
        .Select(b => new BindingOption(Binding.OfMouse(b), Binding.MouseDisplayName(b)));

    private static IEnumerable<BindingOption> Keys => VirtualKeyInfo.Selectable
        .Select(k => new BindingOption(Binding.OfKey(k), "Touche " + VirtualKeyInfo.DisplayName(k)));

    private static readonly Dictionary<PadFamily, IReadOnlyList<BindingOption>> PadFirst = new();
    private static readonly Dictionary<PadFamily, IReadOnlyList<BindingOption>> KeyboardFirst = new();

    /// <summary>Outputs offered for keyboard / mouse sources: the virtual pad first, labelled like the emulated pad.</summary>
    public static IReadOnlyList<BindingOption> PadOutputs(PadFamily family) =>
        Cached(PadFirst, family, () => Pads(family).Concat(Mice).Concat(Keys).ToList());

    /// <summary>Outputs offered for pad sources: keyboard and mouse first.</summary>
    public static IReadOnlyList<BindingOption> KeyboardMouseOutputs(PadFamily family) =>
        Cached(KeyboardFirst, family, () => Mice.Concat(Keys).Concat(Pads(family)).ToList());

    private static IReadOnlyList<BindingOption> Cached(Dictionary<PadFamily, IReadOnlyList<BindingOption>> cache, PadFamily family,
        Func<List<BindingOption>> build)
    {
        if (!cache.TryGetValue(family, out var list)) cache[family] = list = build();
        return list;
    }

    public static IReadOnlyList<Choice> VirtualPadTypes { get; } = new[]
    {
        new Choice(VirtualPadType.Xbox360, "Xbox 360 (XInput) : compatible avec la plupart des jeux PC"),
        new Choice(VirtualPadType.DualShock4, "DualShock 4 (PlayStation 4) : jeux et émulateurs PlayStation"),
        new Choice(VirtualPadType.XboxOneS, "Xbox One S (administrateur)"),
        new Choice(VirtualPadType.XboxSeries, "Xbox Series X|S (administrateur)"),
        new Choice(VirtualPadType.XboxElite2, "Xbox Elite 2, sans les palettes (administrateur)"),
        new Choice(VirtualPadType.DualSense, "DualSense, PS5 (administrateur)"),
        new Choice(VirtualPadType.DualSenseEdge, "DualSense Edge (administrateur)"),
        new Choice(VirtualPadType.DualShock3, "DualShock 3, PS3, sans vibration (administrateur)"),
        new Choice(VirtualPadType.SwitchPro, "Nintendo Switch Pro (administrateur)"),
    };

    public static string Label(Binding b, PadFamily family = PadFamily.Xbox) => b.Type switch
    {
        BindingType.Key => VirtualKeyInfo.DisplayName(b.Key!.Value),
        BindingType.Mouse => Binding.MouseDisplayName(b.Mouse!.Value),
        _ => PadControlInfo.DisplayName(b.Pad!.Value, family),
    };
}

/// <summary>One step of a macro, edited under its mapping.</summary>
public sealed class MacroStepViewModel : ObservableObject
{
    private readonly ProfileViewModel _owner;
    private MacroStep _step;

    public MacroStepViewModel(ProfileViewModel owner, MacroStep step, Action<MacroStepViewModel> remove)
    {
        _owner = owner;
        _step = step;
        RemoveCommand = new RelayCommand(() => remove(this));
    }

    public ICommand RemoveCommand { get; }

    public Binding Output
    {
        get => _step.Output;
        set
        {
            if (value is null) return; // ComboBox sends null while switching lists
            Set(_step with { Output = value.Normalize() });
        }
    }

    public int HoldMs { get => _step.HoldMs; set => Set(_step with { HoldMs = Math.Clamp(value, MacroStep.MinHoldMs, MacroStep.MaxMs) }); }
    public int PauseMs { get => _step.PauseMs; set => Set(_step with { PauseMs = Math.Clamp(value, 0, MacroStep.MaxMs) }); }
    public bool WithNext { get => _step.WithNext; set => Set(_step with { WithNext = value }); }

    public MacroStep ToModel() => _step;

    private void Set(MacroStep step, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        var changed = step != _step;
        _step = step;
        OnPropertyChanged(name); // also shows the clamped value
        if (changed) _owner.NotifyChanged();
    }
}

/// <summary>One mapping of the profile (source → target).</summary>
public sealed class MappingViewModel : ObservableObject
{
    private readonly ProfileViewModel _owner;
    private Binding _source;
    private Binding _target;
    private bool _isCapturing;

    public MappingViewModel(ProfileViewModel owner, Mapping mapping)
    {
        _owner = owner;
        _source = mapping.Source.Normalize();
        _target = mapping.Target.Normalize();
        Shifted = mapping.Shifted;
        _isMacro = mapping.Macro is not null;
        foreach (var step in mapping.Macro ?? new()) Steps.Add(Wrap(step));
        AddStepCommand = new RelayCommand(
            () => { Steps.Add(Wrap(new MacroStep { Output = _target })); _owner.NotifyChanged(); },
            () => Steps.Count < MacroStep.MaxSteps);
        ToggleMacroCommand = new RelayCommand(ToggleMacro);
        _turboHz = mapping.TurboHz;
        CycleTurboCommand = new RelayCommand(CycleTurbo);
    }

    /// <summary>Belongs to the Shift layer.</summary>
    public bool Shifted { get; }

    private int _turboHz;
    public int TurboHz => _turboHz;
    public string TurboLabel => _turboHz == 0 ? "Turbo" : $"Turbo {_turboHz}/s";
    public ICommand CycleTurboCommand { get; }

    /// <summary>Off → 5 → 10 → 15 → 20 presses per second → off.</summary>
    private void CycleTurbo()
    {
        _turboHz = _turboHz >= Mapping.MaxTurboHz ? 0 : _turboHz + 5;
        OnPropertyChanged(nameof(TurboHz));
        OnPropertyChanged(nameof(TurboLabel));
        _owner.NotifyChanged();
    }

    private bool _isMacro;
    public bool IsMacro => _isMacro;
    public ObservableCollection<MacroStepViewModel> Steps { get; } = new();
    public ICommand AddStepCommand { get; }
    public ICommand ToggleMacroCommand { get; }

    public IEnumerable<Binding> Outputs => ToModel().Outputs;

    /// <summary>A recording replaces the steps.</summary>
    public void ReplaceSteps(IEnumerable<MacroStep> steps)
    {
        Steps.Clear();
        foreach (var step in steps) Steps.Add(Wrap(step));
        _owner.NotifyChanged();
    }

    private MacroStepViewModel Wrap(MacroStep step) => new(_owner, step, s => { Steps.Remove(s); _owner.NotifyChanged(); });

    private void ToggleMacro()
    {
        if (_isMacro && Steps.Count > 1 && System.Windows.MessageBox.Show($"Supprimer les {Steps.Count} étapes de cette macro ?", "PadForge",
                System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes) return;
        _isMacro = !_isMacro;
        Steps.Clear();
        if (_isMacro) Steps.Add(Wrap(new MacroStep { Output = _target }));
        OnPropertyChanged(nameof(IsMacro));
        _owner.NotifyChanged();
    }

    public Binding Source
    {
        get => _source;
        set
        {
            if (value is null || value == _source) return;
            _source = value.Normalize();
            OnPropertyChanged();
            OnPropertyChanged(nameof(SourceLabel));
            OnPropertyChanged(nameof(SourceKind));
            _owner.NotifyChanged();
        }
    }

    public Binding Target
    {
        get => _target;
        set
        {
            if (value is null || value == _target) return; // ComboBox sends null while switching lists
            _target = value.Normalize();
            OnPropertyChanged();
            _owner.NotifyChanged();
        }
    }

    /// <summary>Pad sources are labelled like the physical controller used by the profile.</summary>
    public string SourceLabel => BindingOptions.Label(_source, _owner.SourceFamily);

    internal void RefreshLabel() => OnPropertyChanged(nameof(SourceLabel));

    /// <summary>"Key", "MouseLeft", "MouseRight", "Mouse" or "Pad": selects the icon in the view.</summary>
    public string SourceKind => _source.Type switch
    {
        BindingType.Key => "Key",
        BindingType.Mouse when _source.Mouse == MouseButton.Left => "MouseLeft",
        BindingType.Mouse when _source.Mouse == MouseButton.Right => "MouseRight",
        BindingType.Mouse => "Mouse",
        _ => "Pad",
    };

    public bool IsCapturing
    {
        get => _isCapturing;
        set => SetField(ref _isCapturing, value);
    }

    public Mapping ToModel() => new(_source, _target)
    {
        Shifted = Shifted,
        TurboHz = _isMacro ? 0 : _turboHz,
        Macro = _isMacro ? Steps.Select(s => s.ToModel()).ToList() : null,
    };
}

public sealed class ProfileViewModel : ObservableObject
{
    private readonly Action<ProfileViewModel> _changed;
    private readonly Profile _profile;
    private bool _isActive;
    private bool _suppress;

    public ProfileViewModel(Profile profile, Action<ProfileViewModel> changed)
    {
        _profile = profile.Clone();
        _changed = changed;
        _suppress = true;
        Mappings = new ObservableCollection<MappingViewModel>(_profile.Mappings.Select(m => new MappingViewModel(this, m)));
        _suppress = false;
    }

    public Guid Id => _profile.Id;

    public override string ToString() => Name;

    public string Name
    {
        get => _profile.Name;
        set
        {
            var v = string.IsNullOrWhiteSpace(value) ? "Sans nom" : value.Trim();
            if (v == _profile.Name) return;
            _profile.Name = v;
            OnPropertyChanged();
            NotifyChanged();
        }
    }

    public bool IsActive
    {
        get => _isActive;
        set => SetField(ref _isActive, value);
    }

    /// <summary>Drives the list icon: gamepad for profiles that emulate a pad, screen otherwise.</summary>
    public bool UsesVirtualPad => MouseStickEnabled || PadToPadEnabled || Mappings.Any(m => m.Outputs.Any(o => o.Type == BindingType.Pad));

    /// <summary>Physical pad copied onto the virtual pad (pad → pad).</summary>
    public bool PadToPadEnabled { get => _profile.PadToPad.Enabled; set => SetSetting(_profile.PadToPad.Enabled, value, v => _profile.PadToPad.Enabled = v); }

    public ObservableCollection<MappingViewModel> Mappings { get; }

    /// <summary>Light bar colour ("#RRGGBB"), null to leave the pad alone.</summary>
    public static IReadOnlyList<Choice> TriggerModes { get; } = new[]
    {
        new Choice(TriggerMode.Auto, "Automatique : suivent le jeu"),
        new Choice(TriggerMode.Off, "Désactivées"),
        new Choice(TriggerMode.Light, "Résistance légère"),
        new Choice(TriggerMode.Heavy, "Résistance forte"),
        new Choice(TriggerMode.Weapon, "Détente d'arme"),
    };

    // ---- gyroscope → mouse
    public static IReadOnlyList<Choice> GyroAims { get; } = new[]
    {
        new Choice(GyroAim.LeftTrigger, "Gâchette gauche maintenue"),
        new Choice(GyroAim.RightTrigger, "Gâchette droite maintenue"),
        new Choice(GyroAim.LeftShoulder, "L1 / LB maintenu"),
        new Choice(GyroAim.RightShoulder, "R1 / RB maintenu"),
        new Choice(GyroAim.Always, "Toujours"),
    };

    public bool GyroEnabled { get => _profile.Gyro.Enabled; set => SetSetting(_profile.Gyro.Enabled, value, v => _profile.Gyro.Enabled = v); }
    public GyroAim GyroAim { get => _profile.Gyro.Aim; set => SetSetting(_profile.Gyro.Aim, value, v => _profile.Gyro.Aim = v); }
    public double GyroSensitivity { get => _profile.Gyro.Sensitivity; set => SetSetting(_profile.Gyro.Sensitivity, Math.Round(Math.Clamp(value, GyroSettings.MinSensitivity, GyroSettings.MaxSensitivity)), v => _profile.Gyro.Sensitivity = v); }
    public bool GyroInvertY { get => _profile.Gyro.InvertY; set => SetSetting(_profile.Gyro.InvertY, value, v => _profile.Gyro.InvertY = v); }

    public TriggerMode Triggers
    {
        get => _profile.Triggers;
        set
        {
            if (_profile.Triggers == value) return;
            _profile.Triggers = value;
            OnPropertyChanged();
            NotifyChanged();
        }
    }

    public double LeftDeadzone
    {
        get => _profile.LeftDeadzone;
        set
        {
            var v = Math.Round(Math.Clamp(value, 0, Profile.MaxDeadzone), 2);
            if (_profile.LeftDeadzone == v) return;
            _profile.LeftDeadzone = v;
            OnPropertyChanged();
            NotifyChanged();
        }
    }

    public double RightDeadzone
    {
        get => _profile.RightDeadzone;
        set
        {
            var v = Math.Round(Math.Clamp(value, 0, Profile.MaxDeadzone), 2);
            if (_profile.RightDeadzone == v) return;
            _profile.RightDeadzone = v;
            OnPropertyChanged();
            NotifyChanged();
        }
    }

    public string? LightColor
    {
        get => _profile.LightColor;
        set
        {
            var v = LightColors.Parse(value) is null ? null : value!.ToUpperInvariant();
            if (_profile.LightColor == v) return;
            _profile.LightColor = v;
            OnPropertyChanged();
            NotifyChanged();
        }
    }

    /// <summary>Input that switches to the Shift layer while held, or null.</summary>
    public Binding? Shift
    {
        get => _profile.Shift;
        set
        {
            if (_profile.Shift == value) return;
            _profile.Shift = value;
            OnPropertyChanged();
            NotifyChanged();
        }
    }

    public IReadOnlyList<StickOption> Sticks => BindingOptions.Sticks;

    // ---- controllers
    /// <summary>Kind of the emulated pad (Xbox 360 or DualShock 4).</summary>
    public VirtualPadType VirtualPad
    {
        get => _profile.VirtualPad;
        set
        {
            if (_profile.VirtualPad == value) return;
            _profile.VirtualPad = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TargetFamily));
            NotifyChanged();
        }
    }

    /// <summary>Label family of the emulated pad.</summary>
    public PadFamily TargetFamily => PadControlInfo.FamilyOf(_profile.VirtualPad);

    /// <summary>Physical controller key, "" meaning "every controller" (combo boxes handle null badly).</summary>
    public string PhysicalPadChoice
    {
        get => _profile.PhysicalPad ?? "";
        set
        {
            if (value is null) return; // ComboBox sends null while its list changes
            var key = value.Length == 0 ? null : value;
            if (_profile.PhysicalPad == key) return;
            _profile.PhysicalPad = key;
            OnPropertyChanged();
            NotifyChanged();
        }
    }

    /// <summary>Name of the chosen physical controller, kept to show it while it is unplugged.</summary>
    public string? PhysicalPadName
    {
        get => _profile.PhysicalPadName;
        set
        {
            if (_profile.PhysicalPadName == value) return;
            _profile.PhysicalPadName = value;
            NotifyChanged();
        }
    }

    private PadFamily _sourceFamily = PadFamily.Xbox;

    /// <summary>Family of the physical controller currently read (runtime only), used for source labels.</summary>
    public PadFamily SourceFamily
    {
        get => _sourceFamily;
        set
        {
            if (!SetField(ref _sourceFamily, value)) return;
            foreach (var m in Mappings) m.RefreshLabel();
        }
    }

    // ---- mouse → stick
    public bool MouseStickEnabled { get => _profile.MouseStick.Enabled; set => SetSetting(_profile.MouseStick.Enabled, value, v => _profile.MouseStick.Enabled = v); }
    public StickSide MouseStickSide { get => _profile.MouseStick.Stick; set => SetSetting(_profile.MouseStick.Stick, value, v => _profile.MouseStick.Stick = v); }
    public double MouseSensitivity { get => _profile.MouseStick.Sensitivity; set => SetSetting(_profile.MouseStick.Sensitivity, Math.Round(value, 2), v => _profile.MouseStick.Sensitivity = v); }
    public double MouseAntiDeadzone { get => _profile.MouseStick.AntiDeadzone; set => SetSetting(_profile.MouseStick.AntiDeadzone, Math.Round(value, 2), v => _profile.MouseStick.AntiDeadzone = v); }
    public double MouseSmoothing { get => _profile.MouseStick.Smoothing; set => SetSetting(_profile.MouseStick.Smoothing, Math.Round(value, 2), v => _profile.MouseStick.Smoothing = v); }
    public int MouseReleaseDelayMs { get => _profile.MouseStick.ReleaseDelayMs; set => SetSetting(_profile.MouseStick.ReleaseDelayMs, value, v => _profile.MouseStick.ReleaseDelayMs = v); }
    public bool MouseInvertY { get => _profile.MouseStick.InvertY; set => SetSetting(_profile.MouseStick.InvertY, value, v => _profile.MouseStick.InvertY = v); }

    // ---- physical stick → cursor
    public bool PadMouseEnabled { get => _profile.PadMouse.Enabled; set => SetSetting(_profile.PadMouse.Enabled, value, v => _profile.PadMouse.Enabled = v); }
    public StickSide PadMouseStick { get => _profile.PadMouse.Stick; set => SetSetting(_profile.PadMouse.Stick, value, v => _profile.PadMouse.Stick = v); }
    public double PadMouseSpeed { get => _profile.PadMouse.Speed; set => SetSetting(_profile.PadMouse.Speed, Math.Round(Math.Clamp(value, 100, 5000) / 50) * 50, v => _profile.PadMouse.Speed = v); }
    public double PadMouseDeadzone { get => _profile.PadMouse.Deadzone; set => SetSetting(_profile.PadMouse.Deadzone, Math.Round(Math.Clamp(value, 0, 0.6), 2), v => _profile.PadMouse.Deadzone = v); }
    public double PadMouseCurve { get => _profile.PadMouse.Curve; set => SetSetting(_profile.PadMouse.Curve, Math.Round(Math.Clamp(value, 1, 3), 1), v => _profile.PadMouse.Curve = v); }
    public bool PadMouseInvertY { get => _profile.PadMouse.InvertY; set => SetSetting(_profile.PadMouse.InvertY, value, v => _profile.PadMouse.InvertY = v); }

    // ---- blocking
    public bool BlockMappedKeys { get => _profile.Blocking.BlockMappedKeys; set => SetSetting(_profile.Blocking.BlockMappedKeys, value, v => _profile.Blocking.BlockMappedKeys = v); }
    public bool BlockMappedMouseButtons { get => _profile.Blocking.BlockMappedMouseButtons; set => SetSetting(_profile.Blocking.BlockMappedMouseButtons, value, v => _profile.Blocking.BlockMappedMouseButtons = v); }
    public bool BlockMouseMovement { get => _profile.Blocking.BlockMouseMovement; set => SetSetting(_profile.Blocking.BlockMouseMovement, value, v => _profile.Blocking.BlockMouseMovement = v); }

    /// <summary>Hide the physical pad from games (optional HidHide driver).</summary>
    public bool HidePhysicalPad { get => _profile.Blocking.HidePhysicalPad; set => SetSetting(_profile.Blocking.HidePhysicalPad, value, v => _profile.Blocking.HidePhysicalPad = v); }

    private void SetSetting<T>(T current, T value, Action<T> apply, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(current, value)) return;
        apply(value);
        OnPropertyChanged(name);
        NotifyChanged();
    }

    public MappingViewModel AddMapping(Mapping mapping)
    {
        var vm = new MappingViewModel(this, mapping);
        Mappings.Add(vm);
        NotifyChanged();
        return vm;
    }

    public void RemoveMappings(IEnumerable<MappingViewModel> rows)
    {
        var removed = false;
        foreach (var row in rows.ToList()) removed |= Mappings.Remove(row);
        if (removed) NotifyChanged();
    }

    /// <summary>Re-sends the controller choice to the view (after its entry was added to the list).</summary>
    internal void RefreshPhysicalPadChoice() => OnPropertyChanged(nameof(PhysicalPadChoice));

    internal void NotifyChanged()
    {
        if (_suppress) return;
        OnPropertyChanged(nameof(UsesVirtualPad));
        _changed(this);
    }

    public Profile ToModel()
    {
        var p = _profile.Clone();
        p.Mappings = Mappings.Select(m => m.ToModel()).ToList();
        return p;
    }
}
