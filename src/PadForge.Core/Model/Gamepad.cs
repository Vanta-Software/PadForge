namespace PadForge.Core.Model;

/// <summary>Bit flags of the XInput button word (same values as XINPUT_GAMEPAD_*).</summary>
[Flags]
public enum PadButtons : ushort
{
    None = 0,
    DPadUp = 0x0001,
    DPadDown = 0x0002,
    DPadLeft = 0x0004,
    DPadRight = 0x0008,
    Start = 0x0010,
    Back = 0x0020,
    LeftThumb = 0x0040,
    RightThumb = 0x0080,
    LeftShoulder = 0x0100,
    RightShoulder = 0x0200,
    Guide = 0x0400,
    A = 0x1000,
    B = 0x2000,
    X = 0x4000,
    Y = 0x8000,
}

/// <summary>
/// A digital element of an Xbox-style pad. Used both as a source (physical pad) and as a
/// target (virtual pad). Triggers and stick directions are digital views of analog controls:
/// as a source they are "pressed" past a threshold; as a target they produce full deflection.
/// </summary>
public enum PadControl
{
    A, B, X, Y,
    LeftShoulder, RightShoulder,
    Back, Start, Guide,
    LeftThumb, RightThumb,
    DPadUp, DPadDown, DPadLeft, DPadRight,
    LeftTrigger, RightTrigger,
    LeftStickUp, LeftStickDown, LeftStickLeft, LeftStickRight,
    RightStickUp, RightStickDown, RightStickLeft, RightStickRight,
}

public enum StickSide { Left, Right }

/// <summary>Controller family, used for labels (A / Croix / B…) and drawing. Logic stays positional (Xbox layout).</summary>
public enum PadFamily { Xbox, PlayStation, Nintendo, Generic }

/// <summary>Kind of virtual controller created through ViGEmBus.</summary>
public enum VirtualPadType
{
    /// <summary>Xbox 360 controller (XInput): the most widely supported by PC games.</summary>
    Xbox360,

    /// <summary>DualShock 4 (PlayStation 4, HID): for games or emulators that expect a PlayStation pad.</summary>
    DualShock4,

    // the ones below come from the HIDMaestro driver
    XboxOneS,
    XboxSeries,
    XboxElite2,
    DualSense,
    DualSenseEdge,
    DualShock3,
    SwitchPro,
}

/// <summary>Order used for key groups such as ZQSD / WASD: up, left, down, right.</summary>
public enum StickDirection { Up, Left, Down, Right }

/// <summary>Snapshot of an Xbox-style pad, in XInput units.</summary>
public readonly record struct GamepadState(
    PadButtons Buttons,
    byte LeftTrigger,
    byte RightTrigger,
    short LeftX,
    short LeftY,
    short RightX,
    short RightY)
{
    public static GamepadState Neutral => default;

    public bool IsNeutral => this == default;

    /// <summary>Component-wise merge used to combine several physical pads.</summary>
    public static GamepadState Merge(GamepadState a, GamepadState b) => new(
        a.Buttons | b.Buttons,
        Math.Max(a.LeftTrigger, b.LeftTrigger),
        Math.Max(a.RightTrigger, b.RightTrigger),
        Larger(a.LeftX, b.LeftX), Larger(a.LeftY, b.LeftY),
        Larger(a.RightX, b.RightX), Larger(a.RightY, b.RightY));

    private static short Larger(short a, short b) => Math.Abs((int)a) >= Math.Abs((int)b) ? a : b;
}

public static class PadControlInfo
{
    public const byte TriggerThreshold = 128;
    public const short StickThreshold = 16384; // half deflection

    public static PadButtons? ToButton(PadControl c) => c switch
    {
        PadControl.A => PadButtons.A,
        PadControl.B => PadButtons.B,
        PadControl.X => PadButtons.X,
        PadControl.Y => PadButtons.Y,
        PadControl.LeftShoulder => PadButtons.LeftShoulder,
        PadControl.RightShoulder => PadButtons.RightShoulder,
        PadControl.Back => PadButtons.Back,
        PadControl.Start => PadButtons.Start,
        PadControl.Guide => PadButtons.Guide,
        PadControl.LeftThumb => PadButtons.LeftThumb,
        PadControl.RightThumb => PadButtons.RightThumb,
        PadControl.DPadUp => PadButtons.DPadUp,
        PadControl.DPadDown => PadButtons.DPadDown,
        PadControl.DPadLeft => PadButtons.DPadLeft,
        PadControl.DPadRight => PadButtons.DPadRight,
        _ => null,
    };

    /// <summary>Is this control "pressed" in the given physical state?</summary>
    public static bool IsActive(PadControl c, in GamepadState s)
    {
        var button = ToButton(c);
        if (button is { } b) return (s.Buttons & b) != 0;
        return c switch
        {
            PadControl.LeftTrigger => s.LeftTrigger >= TriggerThreshold,
            PadControl.RightTrigger => s.RightTrigger >= TriggerThreshold,
            PadControl.LeftStickUp => s.LeftY >= StickThreshold,
            PadControl.LeftStickDown => s.LeftY <= -StickThreshold,
            PadControl.LeftStickLeft => s.LeftX <= -StickThreshold,
            PadControl.LeftStickRight => s.LeftX >= StickThreshold,
            PadControl.RightStickUp => s.RightY >= StickThreshold,
            PadControl.RightStickDown => s.RightY <= -StickThreshold,
            PadControl.RightStickLeft => s.RightX <= -StickThreshold,
            PadControl.RightStickRight => s.RightX >= StickThreshold,
            _ => false,
        };
    }

    public static PadFamily FamilyOf(VirtualPadType type) => type switch
    {
        VirtualPadType.DualShock4 or VirtualPadType.DualSense or VirtualPadType.DualSenseEdge or VirtualPadType.DualShock3 => PadFamily.PlayStation,
        VirtualPadType.SwitchPro => PadFamily.Nintendo,
        _ => PadFamily.Xbox,
    };

    /// <summary>Label of a control as printed on a pad of the given family (positions follow the Xbox layout).</summary>
    public static string DisplayName(PadControl c, PadFamily family) => family switch
    {
        PadFamily.PlayStation => c switch
        {
            PadControl.A => "Croix ✕",
            PadControl.B => "Rond ○",
            PadControl.X => "Carré □",
            PadControl.Y => "Triangle △",
            PadControl.LeftShoulder => "L1",
            PadControl.RightShoulder => "R1",
            PadControl.LeftTrigger => "Gâchette L2",
            PadControl.RightTrigger => "Gâchette R2",
            PadControl.Back => "Bouton Share / Create",
            PadControl.Start => "Bouton Options",
            PadControl.Guide => "Bouton PS",
            PadControl.LeftThumb => "Clic stick gauche (L3)",
            PadControl.RightThumb => "Clic stick droit (R3)",
            PadControl.DPadUp => "Flèche ↑",
            PadControl.DPadDown => "Flèche ↓",
            PadControl.DPadLeft => "Flèche ←",
            PadControl.DPadRight => "Flèche →",
            _ => DisplayName(c),
        },
        PadFamily.Nintendo => c switch
        {
            PadControl.A => "Bouton B (bas)",
            PadControl.B => "Bouton A (droite)",
            PadControl.X => "Bouton Y (gauche)",
            PadControl.Y => "Bouton X (haut)",
            PadControl.LeftShoulder => "Bouton L",
            PadControl.RightShoulder => "Bouton R",
            PadControl.LeftTrigger => "Gâchette ZL",
            PadControl.RightTrigger => "Gâchette ZR",
            PadControl.Back => "Bouton −",
            PadControl.Start => "Bouton +",
            PadControl.Guide => "Bouton Home",
            _ => DisplayName(c),
        },
        _ => DisplayName(c),
    };

    public static string DisplayName(PadControl c) => c switch
    {
        PadControl.A => "Bouton A",
        PadControl.B => "Bouton B",
        PadControl.X => "Bouton X",
        PadControl.Y => "Bouton Y",
        PadControl.LeftShoulder => "Bumper gauche (LB)",
        PadControl.RightShoulder => "Bumper droit (RB)",
        PadControl.Back => "Bouton Affichage",
        PadControl.Start => "Bouton Menu",
        PadControl.Guide => "Bouton Xbox",
        PadControl.LeftThumb => "Clic stick gauche (L3)",
        PadControl.RightThumb => "Clic stick droit (R3)",
        PadControl.DPadUp => "Croix ↑",
        PadControl.DPadDown => "Croix ↓",
        PadControl.DPadLeft => "Croix ←",
        PadControl.DPadRight => "Croix →",
        PadControl.LeftTrigger => "Gâchette gauche",
        PadControl.RightTrigger => "Gâchette droite",
        PadControl.LeftStickUp => "Stick gauche ↑",
        PadControl.LeftStickDown => "Stick gauche ↓",
        PadControl.LeftStickLeft => "Stick gauche ←",
        PadControl.LeftStickRight => "Stick gauche →",
        PadControl.RightStickUp => "Stick droit ↑",
        PadControl.RightStickDown => "Stick droit ↓",
        PadControl.RightStickLeft => "Stick droit ←",
        PadControl.RightStickRight => "Stick droit →",
        _ => c.ToString(),
    };

    /// <summary>Stick direction targets, or null for other controls.</summary>
    public static (StickSide Side, StickDirection Direction)? AsStickDirection(PadControl c) => c switch
    {
        PadControl.LeftStickUp => (StickSide.Left, StickDirection.Up),
        PadControl.LeftStickLeft => (StickSide.Left, StickDirection.Left),
        PadControl.LeftStickDown => (StickSide.Left, StickDirection.Down),
        PadControl.LeftStickRight => (StickSide.Left, StickDirection.Right),
        PadControl.RightStickUp => (StickSide.Right, StickDirection.Up),
        PadControl.RightStickLeft => (StickSide.Right, StickDirection.Left),
        PadControl.RightStickDown => (StickSide.Right, StickDirection.Down),
        PadControl.RightStickRight => (StickSide.Right, StickDirection.Right),
        _ => null,
    };

    public static PadControl StickControl(StickSide side, StickDirection direction) => (side, direction) switch
    {
        (StickSide.Left, StickDirection.Up) => PadControl.LeftStickUp,
        (StickSide.Left, StickDirection.Left) => PadControl.LeftStickLeft,
        (StickSide.Left, StickDirection.Down) => PadControl.LeftStickDown,
        (StickSide.Left, StickDirection.Right) => PadControl.LeftStickRight,
        (StickSide.Right, StickDirection.Up) => PadControl.RightStickUp,
        (StickSide.Right, StickDirection.Left) => PadControl.RightStickLeft,
        (StickSide.Right, StickDirection.Down) => PadControl.RightStickDown,
        _ => PadControl.RightStickRight,
    };
}
