namespace PadForge.Core.Model;

/// <summary>
/// Windows virtual-key codes. The values are the native VK_* codes so that adapters can
/// cast directly. Letter keys are layout-dependent: on AZERTY the physical key labelled "Z"
/// produces <see cref="Z"/>, which is why "ZQSD" and "WASD" are simply two profiles.
/// </summary>
public enum VirtualKey : ushort
{
    None = 0,
    Back = 0x08, Tab = 0x09, Clear = 0x0C, Enter = 0x0D,
    Pause = 0x13, CapsLock = 0x14, Escape = 0x1B, Space = 0x20,
    PageUp = 0x21, PageDown = 0x22, End = 0x23, Home = 0x24,
    Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28,
    PrintScreen = 0x2C, Insert = 0x2D, Delete = 0x2E,
    D0 = 0x30, D1, D2, D3, D4, D5, D6, D7, D8, D9,
    A = 0x41, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z,
    LWin = 0x5B, RWin = 0x5C, Apps = 0x5D,
    NumPad0 = 0x60, NumPad1, NumPad2, NumPad3, NumPad4, NumPad5, NumPad6, NumPad7, NumPad8, NumPad9,
    Multiply = 0x6A, Add = 0x6B, Separator = 0x6C, Subtract = 0x6D, Decimal = 0x6E, Divide = 0x6F,
    F1 = 0x70, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12,
    F13, F14, F15, F16, F17, F18, F19, F20, F21, F22, F23, F24,
    NumLock = 0x90, ScrollLock = 0x91,
    LShift = 0xA0, RShift = 0xA1, LControl = 0xA2, RControl = 0xA3, LAlt = 0xA4, RAlt = 0xA5,
    Oem1 = 0xBA, OemPlus = 0xBB, OemComma = 0xBC, OemMinus = 0xBD, OemPeriod = 0xBE,
    Oem2 = 0xBF, Oem3 = 0xC0, Oem4 = 0xDB, Oem5 = 0xDC, Oem6 = 0xDD, Oem7 = 0xDE, Oem8 = 0xDF,
    Oem102 = 0xE2,
}

public static class VirtualKeyInfo
{
    /// <summary>Keys offered in the editor, in a friendly order.</summary>
    public static IReadOnlyList<VirtualKey> Selectable { get; } = BuildSelectable();

    private static List<VirtualKey> BuildSelectable()
    {
        var list = new List<VirtualKey>();
        for (var k = VirtualKey.A; k <= VirtualKey.Z; k++) list.Add(k);
        for (var k = VirtualKey.D0; k <= VirtualKey.D9; k++) list.Add(k);
        list.AddRange(new[]
        {
            VirtualKey.Space, VirtualKey.Enter, VirtualKey.Escape, VirtualKey.Tab, VirtualKey.Back,
            VirtualKey.LShift, VirtualKey.RShift, VirtualKey.LControl, VirtualKey.RControl,
            VirtualKey.LAlt, VirtualKey.RAlt, VirtualKey.CapsLock,
            VirtualKey.Up, VirtualKey.Down, VirtualKey.Left, VirtualKey.Right,
            VirtualKey.Insert, VirtualKey.Delete, VirtualKey.Home, VirtualKey.End,
            VirtualKey.PageUp, VirtualKey.PageDown,
        });
        for (var k = VirtualKey.F1; k <= VirtualKey.F12; k++) list.Add(k);
        for (var k = VirtualKey.NumPad0; k <= VirtualKey.NumPad9; k++) list.Add(k);
        list.AddRange(new[]
        {
            VirtualKey.Multiply, VirtualKey.Add, VirtualKey.Subtract, VirtualKey.Decimal, VirtualKey.Divide,
            VirtualKey.Oem1, VirtualKey.OemPlus, VirtualKey.OemComma, VirtualKey.OemMinus, VirtualKey.OemPeriod,
            VirtualKey.Oem2, VirtualKey.Oem3, VirtualKey.Oem4, VirtualKey.Oem5, VirtualKey.Oem6,
            VirtualKey.Oem7, VirtualKey.Oem8, VirtualKey.Oem102,
            VirtualKey.Pause, VirtualKey.ScrollLock, VirtualKey.NumLock, VirtualKey.PrintScreen, VirtualKey.Apps,
        });
        for (var k = VirtualKey.F13; k <= VirtualKey.F24; k++) list.Add(k);
        return list;
    }

    public static string DisplayName(VirtualKey key) => key switch
    {
        >= VirtualKey.D0 and <= VirtualKey.D9 => ((int)key - (int)VirtualKey.D0).ToString(),
        >= VirtualKey.NumPad0 and <= VirtualKey.NumPad9 => $"Pavé num. {(int)key - (int)VirtualKey.NumPad0}",
        VirtualKey.Space => "Espace",
        VirtualKey.Enter => "Entrée",
        VirtualKey.Escape => "Échap",
        VirtualKey.Tab => "Tab",
        VirtualKey.Back => "Retour arrière",
        VirtualKey.LShift => "Maj gauche",
        VirtualKey.RShift => "Maj droite",
        VirtualKey.LControl => "Ctrl gauche",
        VirtualKey.RControl => "Ctrl droite",
        VirtualKey.LAlt => "Alt",
        VirtualKey.RAlt => "Alt Gr",
        VirtualKey.CapsLock => "Verr. Maj",
        VirtualKey.Up => "Flèche haut",
        VirtualKey.Down => "Flèche bas",
        VirtualKey.Left => "Flèche gauche",
        VirtualKey.Right => "Flèche droite",
        VirtualKey.Insert => "Inser",
        VirtualKey.Delete => "Suppr",
        VirtualKey.Home => "Origine",
        VirtualKey.End => "Fin",
        VirtualKey.PageUp => "Page préc.",
        VirtualKey.PageDown => "Page suiv.",
        VirtualKey.Multiply => "Pavé num. *",
        VirtualKey.Add => "Pavé num. +",
        VirtualKey.Subtract => "Pavé num. -",
        VirtualKey.Decimal => "Pavé num. .",
        VirtualKey.Divide => "Pavé num. /",
        VirtualKey.PrintScreen => "Impr. écran",
        VirtualKey.Apps => "Menu",
        VirtualKey.Oem102 => "< >",
        _ => key.ToString(),
    };

    public static bool IsModifier(VirtualKey key) => key is VirtualKey.LShift or VirtualKey.RShift
        or VirtualKey.LControl or VirtualKey.RControl or VirtualKey.LAlt or VirtualKey.RAlt;
}
