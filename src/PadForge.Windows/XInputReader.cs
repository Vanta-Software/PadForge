using PadForge.Core.Model;

namespace PadForge.Windows;

/// <summary>
/// Polls the four XInput slots (Xbox controllers and XInput-compatible pads). Disconnected slots
/// are probed at most once per second, because XInputGetState on an empty slot is comparatively slow.
/// </summary>
public sealed class XInputReader
{
    public const int SlotCount = 4;
    private static readonly TimeSpan ProbeInterval = TimeSpan.FromSeconds(1);

    private readonly bool[] _connected = new bool[SlotCount];
    private readonly TimeSpan[] _nextProbe = new TimeSpan[SlotCount];

    /// <param name="excluded">Slots that must be ignored (the virtual pad, or slots that may be it).</param>
    /// <param name="output">Receives the connected pads.</param>
    public void Poll(TimeSpan now, Func<int, bool> excluded, List<PhysicalPad> output)
    {
        for (var i = 0; i < SlotCount; i++)
        {
            if (excluded(i))
            {
                _connected[i] = false;
                continue;
            }

            if (!_connected[i] && now < _nextProbe[i]) continue;

            if (Native.XInputGetState((uint)i, out var raw) == Native.ERROR_SUCCESS)
            {
                _connected[i] = true;
                var g = raw.Gamepad;
                var state = new GamepadState((PadButtons)g.wButtons, g.bLeftTrigger, g.bRightTrigger,
                    g.sThumbLX, g.sThumbLY, g.sThumbRX, g.sThumbRY);
                output.Add(new PhysicalPad(KeyOf(i), $"Manette Xbox / XInput n° {i + 1}", PadFamily.Xbox, "XInput", state));
            }
            else
            {
                _connected[i] = false;
                _nextProbe[i] = now + ProbeInterval;
            }
        }
    }

    /// <summary>Sets the motors of the pad with this key; XInput keeps them running until told otherwise.</summary>
    public void Rumble(string key, byte large, byte small)
    {
        for (var i = 0; i < SlotCount; i++)
        {
            if (!_connected[i] || KeyOf(i) != key) continue;
            var vibration = new Native.XINPUT_VIBRATION { wLeftMotorSpeed = (ushort)(large * 257), wRightMotorSpeed = (ushort)(small * 257) };
            Native.XInputSetState((uint)i, ref vibration);
        }
    }

    public static string KeyOf(int slot) => "xinput:" + slot;

    public bool IsConnected(int slot) => _connected[slot];
}
