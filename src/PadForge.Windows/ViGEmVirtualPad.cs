using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.DualShock4;
using Nefarius.ViGEm.Client.Targets.Xbox360;
using PadForge.Core.Engine;
using PadForge.Core.Model;

namespace PadForge.Windows;

/// <summary>Creates the ViGEmBus virtual controller of the requested kind.</summary>
public static class ViGEmVirtualPad
{
    public static IVirtualPad Create(VirtualPadType type) => type switch
    {
        VirtualPadType.DualShock4 => new ViGEmDualShock4Pad(),
        VirtualPadType.Xbox360 => new ViGEmXbox360Pad(),
        _ => new HidMaestroPad(type),
    };

    public static string DisplayName(VirtualPadType type) => type switch
    {
        VirtualPadType.DualShock4 => "DualShock 4",
        VirtualPadType.XboxOneS => "Xbox One S",
        VirtualPadType.XboxSeries => "Xbox Series X|S",
        VirtualPadType.XboxElite2 => "Xbox Elite 2",
        VirtualPadType.DualSense => "DualSense",
        VirtualPadType.DualSenseEdge => "DualSense Edge",
        VirtualPadType.DualShock3 => "DualShock 3",
        VirtualPadType.SwitchPro => "Switch Pro",
        _ => "Xbox 360",
    };
}

/// <summary>
/// Virtual Xbox 360 controller provided by the ViGEmBus driver. Windows and games see it
/// as a regular XInput device. Throws <see cref="Nefarius.ViGEm.Client.Exceptions.VigemBusNotFoundException"/>
/// when the driver is not installed.
/// </summary>
public sealed class ViGEmXbox360Pad : IVirtualPad
{
    private readonly ViGEmClient _client;
    private IXbox360Controller? _pad;
    private int? _userIndex;
    private volatile int _rumble; // written by the ViGEm feedback thread: large << 8 | small

    public (byte Large, byte Small) Rumble => ((byte)(_rumble >> 8), (byte)_rumble);

    public ViGEmXbox360Pad()
    {
        _client = new ViGEmClient();
    }

    public bool IsConnected => _pad is not null;

    public bool UsesXInputSlot => true;

    public int? UserIndex
    {
        get
        {
            if (_userIndex is not null || _pad is null) return _userIndex;
            try
            {
                _userIndex = _pad.UserIndex;
            }
            catch (Exception)
            {
                // Windows has not assigned an XInput slot yet.
            }
            return _userIndex;
        }
    }

    public void Connect()
    {
        if (_pad is not null) return;
        var pad = _client.CreateXbox360Controller();
        pad.AutoSubmitReport = false;
        pad.FeedbackReceived += (_, e) => _rumble = e.LargeMotor << 8 | e.SmallMotor;
        _rumble = 0;
        pad.Connect();
        _pad = pad;
        _userIndex = null;
        Submit(GamepadState.Neutral);
    }

    public void Disconnect()
    {
        var pad = _pad;
        if (pad is null) return;
        try
        {
            Submit(GamepadState.Neutral);
            pad.Disconnect();
        }
        catch (Exception)
        {
            // already gone
        }
        _pad = null;
        _userIndex = null;
        _rumble = 0;
    }

    public void Submit(in GamepadState s)
    {
        var pad = _pad;
        if (pad is null) return;
        pad.SetButtonsFull((ushort)s.Buttons);
        pad.SetSliderValue(Xbox360Slider.LeftTrigger, s.LeftTrigger);
        pad.SetSliderValue(Xbox360Slider.RightTrigger, s.RightTrigger);
        pad.SetAxisValue(Xbox360Axis.LeftThumbX, s.LeftX);
        pad.SetAxisValue(Xbox360Axis.LeftThumbY, s.LeftY);
        pad.SetAxisValue(Xbox360Axis.RightThumbX, s.RightX);
        pad.SetAxisValue(Xbox360Axis.RightThumbY, s.RightY);
        pad.SubmitReport();
    }

    public void Dispose()
    {
        Disconnect();
        _client.Dispose();
    }
}

/// <summary>
/// Virtual DualShock 4 (PlayStation 4) controller provided by ViGEmBus. Games see it as a HID
/// PlayStation pad (not through XInput). The Xbox-layout state is converted positionally:
/// A → Croix, B → Rond, X → Carré, Y → Triangle, Back → Share, Start → Options, Guide → PS.
/// </summary>
public sealed class ViGEmDualShock4Pad : IVirtualPad
{
    private readonly ViGEmClient _client;
    private IDualShock4Controller? _pad;
    private volatile int _rumble;

    public (byte Large, byte Small) Rumble => ((byte)(_rumble >> 8), (byte)_rumble);

    public ViGEmDualShock4Pad()
    {
        _client = new ViGEmClient();
    }

    public bool IsConnected => _pad is not null;

    public bool UsesXInputSlot => false;

    public int? UserIndex => null;

    public void Connect()
    {
        if (_pad is not null) return;
        var pad = _client.CreateDualShock4Controller();
        pad.AutoSubmitReport = false;
#pragma warning disable CS0618 // the replacement (raw output reports) needs its own read thread
        pad.FeedbackReceived += (_, e) => _rumble = e.LargeMotor << 8 | e.SmallMotor;
#pragma warning restore CS0618
        _rumble = 0;
        pad.Connect();
        _pad = pad;
        Submit(GamepadState.Neutral);
    }

    public void Disconnect()
    {
        var pad = _pad;
        if (pad is null) return;
        try
        {
            Submit(GamepadState.Neutral);
            pad.Disconnect();
        }
        catch (Exception)
        {
            // already gone
        }
        _pad = null;
        _rumble = 0;
    }

    public void Submit(in GamepadState s)
    {
        var pad = _pad;
        if (pad is null) return;
        var b = s.Buttons;
        pad.SetButtonState(DualShock4Button.Cross, (b & PadButtons.A) != 0);
        pad.SetButtonState(DualShock4Button.Circle, (b & PadButtons.B) != 0);
        pad.SetButtonState(DualShock4Button.Square, (b & PadButtons.X) != 0);
        pad.SetButtonState(DualShock4Button.Triangle, (b & PadButtons.Y) != 0);
        pad.SetButtonState(DualShock4Button.ShoulderLeft, (b & PadButtons.LeftShoulder) != 0);
        pad.SetButtonState(DualShock4Button.ShoulderRight, (b & PadButtons.RightShoulder) != 0);
        pad.SetButtonState(DualShock4Button.Share, (b & PadButtons.Back) != 0);
        pad.SetButtonState(DualShock4Button.Options, (b & PadButtons.Start) != 0);
        pad.SetButtonState(DualShock4Button.ThumbLeft, (b & PadButtons.LeftThumb) != 0);
        pad.SetButtonState(DualShock4Button.ThumbRight, (b & PadButtons.RightThumb) != 0);
        pad.SetButtonState(DualShock4Button.TriggerLeft, s.LeftTrigger > 0);
        pad.SetButtonState(DualShock4Button.TriggerRight, s.RightTrigger > 0);
        pad.SetButtonState(DualShock4SpecialButton.Ps, (b & PadButtons.Guide) != 0);
        pad.SetDPadDirection(DPad(b));
        pad.SetSliderValue(DualShock4Slider.LeftTrigger, s.LeftTrigger);
        pad.SetSliderValue(DualShock4Slider.RightTrigger, s.RightTrigger);
        pad.SetAxisValue(DualShock4Axis.LeftThumbX, ToByte(s.LeftX));
        pad.SetAxisValue(DualShock4Axis.LeftThumbY, ToByte(-s.LeftY)); // DS4: 0 = up
        pad.SetAxisValue(DualShock4Axis.RightThumbX, ToByte(s.RightX));
        pad.SetAxisValue(DualShock4Axis.RightThumbY, ToByte(-s.RightY));
        pad.SubmitReport();
    }

    /// <summary>XInput axis (-32768..32767) → DS4 axis (0..255, centre 128).</summary>
    internal static byte ToByte(int v) => (byte)Math.Clamp((v + 32768) >> 8, 0, 255);

    internal static DualShock4DPadDirection DPad(PadButtons b)
    {
        var up = (b & PadButtons.DPadUp) != 0;
        var down = (b & PadButtons.DPadDown) != 0;
        var left = (b & PadButtons.DPadLeft) != 0;
        var right = (b & PadButtons.DPadRight) != 0;
        if (up && down) up = down = false;
        if (left && right) left = right = false;
        return (up, down, left, right) switch
        {
            (true, _, true, _) => DualShock4DPadDirection.Northwest,
            (true, _, _, true) => DualShock4DPadDirection.Northeast,
            (_, true, true, _) => DualShock4DPadDirection.Southwest,
            (_, true, _, true) => DualShock4DPadDirection.Southeast,
            (true, _, _, _) => DualShock4DPadDirection.North,
            (_, true, _, _) => DualShock4DPadDirection.South,
            (_, _, true, _) => DualShock4DPadDirection.West,
            (_, _, _, true) => DualShock4DPadDirection.East,
            _ => DualShock4DPadDirection.None,
        };
    }

    public void Dispose()
    {
        Disconnect();
        _client.Dispose();
    }
}
