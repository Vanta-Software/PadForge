using System.Text.Json.Serialization;

namespace PadForge.Core.Model;

public enum BindingType { Key, Mouse, Pad }

public enum MouseButton { Left, Right, Middle, X1, X2 }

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
        _ => b.ToString(),
    };
}

public sealed class Mapping
{
    public Binding Source { get; set; } = Binding.OfKey(VirtualKey.Space);
    public Binding Target { get; set; } = Binding.OfPad(PadControl.A);

    public Mapping() { }

    public Mapping(Binding source, Binding target)
    {
        Source = source;
        Target = target;
    }

    public Mapping Clone() => new(Source, Target);
}
