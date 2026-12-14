using PadForge.Core.Model;

namespace PadForge.Windows;

/// <summary>One connected physical controller.</summary>
/// <param name="Key">Stable identifier saved in profiles ("xinput:0", "sdl:054c0ce6:0"…).</param>
/// <param name="Name">Name shown to the user.</param>
/// <param name="Source">Reading API: "XInput" or "SDL".</param>
/// <param name="ColorCode">DualSense body colour code (see DualSense.Edition), null when unknown.</param>
/// <param name="Battery">Charge, null when the pad is wired or does not say.</param>
/// <param name="WheelAxes">Raw axes of a steering wheel (for calibration), null for a controller.</param>
/// <param name="InstancePath">Windows device instance path, or null when the pad cannot be hidden (XInput).</param>
public sealed record PhysicalPad(string Key, string Name, PadFamily Family, string Source, GamepadState State, string? InstancePath = null, string? ColorCode = null, Battery? Battery = null,
    bool HasGyro = false, (float Pitch, float Yaw) Gyro = default,
    short[]? WheelAxes = null);

/// <summary>Physical controllers seen during one engine step, plus the selection of the active profile.</summary>
public sealed class PhysicalPadsSnapshot
{
    public static PhysicalPadsSnapshot Empty { get; } = new(Array.Empty<PhysicalPad>(), null);

    public PhysicalPadsSnapshot(IReadOnlyList<PhysicalPad> pads, string? selectedKey)
    {
        Pads = pads;
        SelectedKey = selectedKey;
        Merged = MergedFor(selectedKey);
    }

    public IReadOnlyList<PhysicalPad> Pads { get; }

    /// <summary>Controller chosen by the profile, or null for "all controllers".</summary>
    public string? SelectedKey { get; }

    /// <summary>The state fed to the remapping engine (selected controller, or every controller combined).</summary>
    public GamepadState Merged { get; }

    public int ConnectedCount => Pads.Count;

    public PhysicalPad? Selected => SelectedKey is null ? null : Pads.FirstOrDefault(p => p.Key == SelectedKey);

    /// <summary>True when the profile's controller (or, for "all", any controller) is connected.</summary>
    public bool SelectedConnected => SelectedKey is null ? Pads.Count > 0 : Selected is not null;

    /// <summary>Family used for labels: the selected pad, the only pad, or Xbox by default.</summary>
    public PadFamily SelectedFamily =>
        Selected?.Family ?? (SelectedKey is null && Pads.Count > 0 && Pads.All(p => p.Family == Pads[0].Family) ? Pads[0].Family : PadFamily.Xbox);

    public GamepadState MergedFor(string? key)
    {
        var merged = GamepadState.Neutral;
        foreach (var pad in Pads)
        {
            if (key is null || pad.Key == key) merged = GamepadState.Merge(merged, pad.State);
        }
        return merged;
    }
}
