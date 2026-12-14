namespace PadForge.Core.Model;

public sealed class MouseStickSettings
{
    public bool Enabled { get; set; }
    public StickSide Stick { get; set; } = StickSide.Right;

    /// <summary>
    /// Deflection per unit of mouse speed. At 1.0 the stick reaches full deflection
    /// when the mouse moves at 10 counts per millisecond.
    /// </summary>
    public double Sensitivity { get; set; } = 2.0;

    /// <summary>Minimum deflection (0..0.9) applied as soon as the mouse moves, to beat in-game dead zones.</summary>
    public double AntiDeadzone { get; set; } = 0.15;

    /// <summary>Exponential smoothing factor (0 = none, 0.9 = heavy).</summary>
    public double Smoothing { get; set; } = 0.4;

    /// <summary>Time without movement after which the stick snaps back to neutral.</summary>
    public int ReleaseDelayMs { get; set; } = 40;

    public bool InvertY { get; set; }

    public MouseStickSettings Clone() => (MouseStickSettings)MemberwiseClone();
}

/// <summary>A physical stick moves the mouse cursor (pad → keyboard / mouse mode).</summary>
public sealed class PadMouseSettings
{
    public bool Enabled { get; set; }
    public StickSide Stick { get; set; } = StickSide.Right;

    /// <summary>Cursor speed in pixels per second at full deflection.</summary>
    public double Speed { get; set; } = 1200;

    /// <summary>Stick dead zone (0..0.6): smaller deflections do not move the cursor.</summary>
    public double Deadzone { get; set; } = 0.15;

    /// <summary>Response curve exponent (1 = linear, 3 = very precise near the centre).</summary>
    public double Curve { get; set; } = 2.0;

    public bool InvertY { get; set; }

    public PadMouseSettings Clone() => (PadMouseSettings)MemberwiseClone();
}

/// <summary>The controller's gyroscope moves the mouse cursor (DualSense, DualShock 4, Switch Pro).</summary>
public sealed class GyroSettings
{
    public bool Enabled { get; set; }

    /// <summary>Pixels per degree the pad turns.</summary>
    public double Sensitivity { get; set; } = 15;
    public const double MinSensitivity = 2, MaxSensitivity = 50;

    /// <summary>What must be held for the gyroscope to aim.</summary>
    public GyroAim Aim { get; set; } = GyroAim.LeftTrigger;

    public bool InvertY { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public PadControl? HoldControl => Aim switch
    {
        GyroAim.LeftTrigger => PadControl.LeftTrigger,
        GyroAim.RightTrigger => PadControl.RightTrigger,
        GyroAim.LeftShoulder => PadControl.LeftShoulder,
        GyroAim.RightShoulder => PadControl.RightShoulder,
        _ => null,
    };

    public GyroSettings Clone() => (GyroSettings)MemberwiseClone();
}

public enum GyroAim { LeftTrigger, RightTrigger, LeftShoulder, RightShoulder, Always }

/// <summary>Pad → pad: the physical controller is copied onto the virtual one.</summary>
public sealed class PadToPadSettings
{
    /// <summary>
    /// Copy every physical control that is not remapped (buttons, analog sticks and triggers) onto the
    /// virtual pad. Remapped controls follow their mapping instead.
    /// </summary>
    public bool Enabled { get; set; }

    public PadToPadSettings Clone() => (PadToPadSettings)MemberwiseClone();
}

/// <summary>
/// Which physical inputs PadForge hides from other applications while the profile is active.
/// Keyboard and mouse blocking uses low-level hooks; hiding the pad needs the optional HidHide driver.
/// </summary>
public sealed class BlockingSettings
{
    /// <summary>Hide keys that are used as a source by a mapping.</summary>
    public bool BlockMappedKeys { get; set; }

    /// <summary>Hide mouse buttons that are used as a source by a mapping.</summary>
    public bool BlockMappedMouseButtons { get; set; }

    /// <summary>Freeze the cursor while the mouse drives a stick (the movement only feeds the stick).</summary>
    public bool BlockMouseMovement { get; set; }

    /// <summary>
    /// Hide the physical controller from other applications, so a game only sees the virtual one.
    /// Needs the optional HidHide driver; has no effect on Xbox / XInput controllers.
    /// </summary>
    public bool HidePhysicalPad { get; set; }

    public BlockingSettings Clone() => (BlockingSettings)MemberwiseClone();
}

public sealed class Profile
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Nouveau profil";
    public string Description { get; set; } = "";
    public List<Mapping> Mappings { get; set; } = new();

    /// <summary>Input that, while held, switches to the <see cref="Mapping.Shifted"/> mappings. Null = no Shift layer.</summary>
    public Binding? Shift { get; set; }

    /// <summary>Light bar colour of the PlayStation pad read by the profile ("#RRGGBB"), or null to leave it alone.</summary>
    public string? LightColor { get; set; }

    /// <summary>Adaptive triggers of the DualSense read by the profile.</summary>
    public TriggerMode Triggers { get; set; }

    /// <summary>Share of the travel around the centre where a physical stick reads as still (0 = none).</summary>
    public double LeftDeadzone { get; set; }
    public double RightDeadzone { get; set; }
    public const double MaxDeadzone = 0.4;
    public GyroSettings Gyro { get; set; } = new();
    public MouseStickSettings MouseStick { get; set; } = new();
    public BlockingSettings Blocking { get; set; } = new();

    /// <summary>Physical stick → mouse cursor.</summary>
    public PadMouseSettings PadMouse { get; set; } = new();

    /// <summary>Physical pad → virtual pad passthrough.</summary>
    public PadToPadSettings PadToPad { get; set; } = new();

    /// <summary>Kind of virtual controller emulated for keyboard / mouse → pad mappings.</summary>
    public VirtualPadType VirtualPad { get; set; } = VirtualPadType.Xbox360;

    /// <summary>
    /// Physical controller read for pad → keyboard / mouse mappings (key from the pad list),
    /// or null to combine every connected controller.
    /// </summary>
    public string? PhysicalPad { get; set; }

    /// <summary>Display name of <see cref="PhysicalPad"/>, shown while that controller is unplugged.</summary>
    public string? PhysicalPadName { get; set; }
    /// <summary>True when the profile needs the virtual pad (any pad target or the mouse stick).</summary>
    public bool UsesVirtualPad =>
        MouseStick.Enabled || PadToPad.Enabled || Mappings.Any(m => m.Outputs.Any(o => o.Type == BindingType.Pad));

    public Profile Clone(bool newIdentity = false) => new()
    {
        SchemaVersion = SchemaVersion,
        Id = newIdentity ? Guid.NewGuid() : Id,
        Name = Name,
        Description = Description,
        Mappings = Mappings.Select(m => m.Clone()).ToList(),
        Shift = Shift,
        LightColor = LightColor,
        Triggers = Triggers,
        LeftDeadzone = LeftDeadzone,
        RightDeadzone = RightDeadzone,
        Gyro = Gyro.Clone(),
        MouseStick = MouseStick.Clone(),
        Blocking = Blocking.Clone(),
        PadMouse = PadMouse.Clone(),
        PadToPad = PadToPad.Clone(),
        VirtualPad = VirtualPad,
        PhysicalPad = PhysicalPad,
        PhysicalPadName = PhysicalPadName,
    };
}

public enum TriggerMode
{
    /// <summary>Follows the game: its own effects, otherwise its vibration.</summary>
    Auto,
    Off,
    Light,
    Heavy,
    Weapon,
}

public static class LightColors
{
    public static (byte R, byte G, byte B)? Parse(string? hex) =>
        hex is { Length: 7 } && hex[0] == '#' && int.TryParse(hex.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out var v)
            ? ((byte)(v >> 16), (byte)(v >> 8), (byte)v)
            : null;
}

public sealed record Hotkey(VirtualKey Key, bool Ctrl = false, bool Alt = false, bool Shift = false)
{
    public override string ToString()
    {
        var parts = new List<string>();
        if (Ctrl) parts.Add("Ctrl");
        if (Alt) parts.Add("Alt");
        if (Shift) parts.Add("Maj");
        parts.Add(VirtualKeyInfo.DisplayName(Key));
        return string.Join(" + ", parts);
    }
}

public sealed class AppSettings
{
    public Guid? ActiveProfileId { get; set; }

    /// <summary>Global shortcut that suspends / resumes remapping, even inside a game.</summary>
    public Hotkey ToggleHotkey { get; set; } = new(VirtualKey.F8);

    /// <summary>Start with remapping suspended.</summary>
    public bool StartSuspended { get; set; }

    /// <summary>Back + D-pad left / right on the controller changes profile.</summary>
    public bool PadProfileSwitch { get; set; } = true;

    /// <summary>Version whose "test version" warning has been shown.</summary>
    public string? WarnedVersion { get; set; }

    public AnimationSettings Animation { get; set; } = new();

    /// <summary>Steering wheel read as a controller.</summary>
    public WheelSettings Wheel { get; set; } = new();

    public UpdateSettings Updates { get; set; } = new();

    public GameModeSettings GameMode { get; set; } = new();
}

/// <summary>Update checks against the project's GitHub releases (no account, no personal data sent).</summary>
public sealed class UpdateSettings
{
    /// <summary>Check for a new version at startup and every few hours.</summary>
    public bool CheckAutomatically { get; set; } = true;

    /// <summary>Version the user chose to skip ("1.2.0"), or null.</summary>
    public string? SkippedVersion { get; set; }
}

/// <summary>Animated light-waves background of the window (purely cosmetic).</summary>
public sealed class AnimationSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>Background shown: null (ribbons), "preset:name" or <see cref="CustomImage"/>.</summary>
    public string? Image { get; set; }

    /// <summary>File name, in the data folder, of the user's own picture, or null.</summary>
    public string? CustomImage { get; set; }

    /// <summary>Speed multiplier (0.25 – 2).</summary>
    public double Speed { get; set; } = 1.0;

    /// <summary>Brightness multiplier (0.2 – 1.5).</summary>
    public double Brightness { get; set; } = 1.0;
}
