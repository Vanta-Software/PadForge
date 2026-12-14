using System.Text.Json.Serialization;

namespace PadForge.Core.Model;

public enum BindingType { Key, Mouse, Pad }

/// <summary>WheelUp / WheelDown are outputs only: one notch per press, turbo to keep scrolling.</summary>
public enum MouseButton { Left, Right, Middle, X1, X2, WheelUp, WheelDown }

/// <summary>
/// One end of a mapping: a keyboard key, a mouse button or a pad control.
/// It is a value type in spirit (record) so it can be used as a dictionary key.
/// </summary>
public sealed record Binding
{
    public BindingType Type { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public VirtualKey? Key { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MouseButton? Mouse { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PadControl? Pad { get; init; }

    public static Binding OfKey(VirtualKey key) => new() { Type = BindingType.Key, Key = key };
    public static Binding OfMouse(MouseButton button) => new() { Type = BindingType.Mouse, Mouse = button };
    public static Binding OfPad(PadControl control) => new() { Type = BindingType.Pad, Pad = control };

    [JsonIgnore]
    public bool IsValid => Type switch
    {
        BindingType.Key => Key is { } k && k != VirtualKey.None,
        BindingType.Mouse => Mouse is not null,
        BindingType.Pad => Pad is not null,
        _ => false,
    };

    /// <summary>Drops the fields that do not belong to <see cref="Type"/>.</summary>
    public Binding Normalize() => Type switch
    {
        BindingType.Key => new Binding { Type = Type, Key = Key },
        BindingType.Mouse => new Binding { Type = Type, Mouse = Mouse },
        BindingType.Pad => new Binding { Type = Type, Pad = Pad },
        _ => this,
    };

    public override string ToString() => Type switch
    {
        BindingType.Key when Key is { } k => "Clavier : " + VirtualKeyInfo.DisplayName(k),
        BindingType.Mouse when Mouse is { } m => "Souris : " + MouseDisplayName(m),
        BindingType.Pad when Pad is { } p => "Manette : " + PadControlInfo.DisplayName(p),
        _ => "(non défini)",
    };

    public static string MouseDisplayName(MouseButton b) => b switch
    {
        MouseButton.Left => "Clic gauche",
        MouseButton.Right => "Clic droit",
        MouseButton.Middle => "Clic molette",
        MouseButton.X1 => "Bouton latéral 1",
        MouseButton.X2 => "Bouton latéral 2",
        MouseButton.WheelUp => "Molette vers le haut",
        MouseButton.WheelDown => "Molette vers le bas",
        _ => b.ToString(),
    };
}

/// <summary>One step of a macro: press <see cref="Output"/>, hold it, release it, wait.</summary>
public sealed record MacroStep
{
    public const int MaxSteps = 50;
    public const int MinHoldMs = 10, MaxMs = 5000;

    public Binding Output { get; init; } = Binding.OfKey(VirtualKey.E);
    public int HoldMs { get; init; } = 50;
    public int PauseMs { get; init; } = 50;

    /// <summary>Keep this output held while the next step runs (Ctrl + C…).</summary>
    public bool WithNext { get; init; }
}

public sealed class Mapping
{
    public Binding Source { get; set; } = Binding.OfKey(VirtualKey.Space);
    public Binding Target { get; set; } = Binding.OfPad(PadControl.A);

    /// <summary>Only applies while the profile's Shift input is held.</summary>
    public bool Shifted { get; set; }

    /// <summary>When set, the input plays these steps once instead of holding <see cref="Target"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<MacroStep>? Macro { get; set; }

    /// <summary>Above 20 presses per second, games start missing them.</summary>
    public const int MaxTurboHz = 20;

    /// <summary>Presses per second while the input is held (turbo); 0 = a normal hold. Ignored by macros.</summary>
    public int TurboHz { get; set; }

    /// <summary>Everything this mapping can emit.</summary>
    [JsonIgnore]
    public IEnumerable<Binding> Outputs => Macro?.Select(s => s.Output) ?? new[] { Target };

    public Mapping() { }

    public Mapping(Binding source, Binding target)
    {
        Source = source;
        Target = target;
    }

    public Mapping Clone() => new(Source, Target) { Shifted = Shifted, TurboHz = TurboHz, Macro = Macro?.ToList() };
}
