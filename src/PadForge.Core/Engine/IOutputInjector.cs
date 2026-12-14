using PadForge.Core.Model;

namespace PadForge.Core.Engine;

/// <summary>Emits synthetic keyboard and mouse events (implemented with SendInput on Windows).</summary>
public interface IOutputInjector
{
    void KeyDown(VirtualKey key);
    void KeyUp(VirtualKey key);
    void MouseDown(MouseButton button);
    void MouseUp(MouseButton button);

    /// <summary>Moves the cursor by a relative amount in pixels.</summary>
    void MouseMove(int dx, int dy);
}

/// <summary>A virtual controller exposed to the system (implemented with ViGEmBus on Windows).</summary>
public interface IVirtualPad : IDisposable
{
    bool IsConnected { get; }

    /// <summary>True when the virtual pad occupies an XInput slot (Xbox 360), so it must be ignored when reading XInput.</summary>
    bool UsesXInputSlot { get; }

    /// <summary>XInput slot (0-3) used by the virtual pad, if Windows reported it yet.</summary>
    int? UserIndex { get; }

    /// <summary>Latest vibration asked by the game: large (low frequency) and small (high frequency) motors.</summary>
    (byte Large, byte Small) Rumble { get; }

    /// <summary>Adaptive trigger effects the game asked of a virtual DualSense (null: none so far).</summary>
    (byte[]? Left, byte[]? Right) Triggers => default;

    /// <summary>Forgets those effects: a game that closes does not always release them.</summary>
    void ResetTriggers() { }

    void Connect();
    void Disconnect();
    void Submit(in GamepadState state);
}
