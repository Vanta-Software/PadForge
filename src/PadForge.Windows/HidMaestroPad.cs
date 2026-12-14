using System.Runtime.InteropServices;
using HIDMaestro;
using PadForge.Core.Engine;
using PadForge.Core.Model;

namespace PadForge.Windows;

/// <summary>HIDMaestro installs its driver and creates its devices with administrator rights only.</summary>
public sealed class ElevationRequiredException : Exception { }

/// <summary>Virtual controller provided by the HIDMaestro driver.</summary>
public sealed class HidMaestroPad : IVirtualPad
{
    private static HMContext? _context;
    private readonly VirtualPadType _type;
    private HMController? _pad;
    private HMProfile? _profile;
    private volatile int _rumble; // large << 8 | small
    private volatile byte[]? _leftTrigger, _rightTrigger; // written by the feedback thread

    public HidMaestroPad(VirtualPadType type) => _type = type;

    private static string ProfileId(VirtualPadType type) => type switch
    {
        VirtualPadType.XboxOneS => "xbox-one-s",
        VirtualPadType.XboxSeries => "xbox-series-xs",
        VirtualPadType.XboxElite2 => "xbox-elite-v2",
        VirtualPadType.DualSense => "dualsense",
        VirtualPadType.DualSenseEdge => "dualsense-edge",
        VirtualPadType.DualShock3 => "dualshock-3-full",
        VirtualPadType.SwitchPro => "switch-pro-usb", // the Bluetooth profile would pass for a real pad
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    public bool IsConnected => _pad is not null;

    public bool UsesXInputSlot => _type is VirtualPadType.XboxOneS or VirtualPadType.XboxSeries or VirtualPadType.XboxElite2;

    public int? UserIndex { get; private set; }

    public (byte Large, byte Small) Rumble => ((byte)(_rumble >> 8), (byte)_rumble);

    public (byte[]? Left, byte[]? Right) Triggers => (_leftTrigger, _rightTrigger);

    public void ResetTriggers() => _leftTrigger = _rightTrigger = null;

    public void Connect()
    {
        if (_pad is not null) return;
        if (!Environment.IsPrivilegedProcess) throw new ElevationRequiredException();
        if (_context is null)
        {
            var context = new HMContext();
            context.LoadDefaultProfiles();
            context.InstallDriver();
            _context = context;
        }
        _profile = _context.GetProfile(ProfileId(_type))!;
        var before = XInputSlots();
        // shortcut: blocks the engine loop while Windows creates the device (under a second); move off-thread if it shows
        var pad = _context.CreateController(_profile);
        _context.FinalizeNames();
        _rumble = 0;
        _leftTrigger = _rightTrigger = null;
        pad.OutputDecoded += (_, e) =>
        {
            // DualSense only: the flags say which trigger this report sets
            if (e.Fields.TryGetValue("validFlag0", out var f) && Convert.ToByte(f) is var flags)
            {
                if ((flags & 0x04) != 0 && e.Fields.TryGetValue("rightTriggerEffect", out var rt)) _rightTrigger = Effect(rt);
                if ((flags & 0x08) != 0 && e.Fields.TryGetValue("leftTriggerEffect", out var lt)) _leftTrigger = Effect(lt);
            }
            if (e.Fields.TryGetValue("leftMotor", out var l) && e.Fields.TryGetValue("rightMotor", out var r))
                _rumble = Convert.ToByte(l) << 8 | Convert.ToByte(r);
        };
        pad.OutputReceived += (_, p) =>
        {
            var d = p.Data.Span;
            if (!UsesXInputSlot || d.Length < 5) return; // the others are decoded above
            if (p.Source.ToString() == "XInput" && d[4] == 2) _rumble = d[2] << 8 | d[3];
            else if (p.ReportId == 15) _rumble = Percent(d[2]) << 8 | Percent(d[3]); // HID report, motors in percent
        };
        _pad = pad;
        Submit(GamepadState.Neutral);

        UserIndex = null;
        for (var i = 0; UsesXInputSlot && UserIndex is null && i < 30; i++)
        {
            var added = XInputSlots() & ~before;
            if (added != 0) UserIndex = int.TrailingZeroCount(added);
            else Thread.Sleep(50);
        }
    }

    private static byte[]? Effect(object field) =>
        field is byte[] { Length: TriggerEffects.Length } block ? (byte[])block.Clone() : null;

    private static int Percent(byte v) => Math.Min((int)v, 100) * 255 / 100;

    public void Submit(in GamepadState s)
    {
        var pad = _pad;
        if (pad is null) return;
        var held = s.Buttons;
        var buttons = HMButton.None;
        void Map(PadButtons from, HMButton to)
        {
            if ((held & from) != 0) buttons |= to;
        }
        Map(PadButtons.A, HMButton.A);
        Map(PadButtons.B, HMButton.B);
        Map(PadButtons.X, HMButton.X);
        Map(PadButtons.Y, HMButton.Y);
        Map(PadButtons.LeftShoulder, HMButton.LeftBumper);
        Map(PadButtons.RightShoulder, HMButton.RightBumper);
        if (_type == VirtualPadType.SwitchPro)
        {
            // this profile numbers its buttons differently: ZL and ZR sit where Back and Start usually are
            Map(PadButtons.Back, HMButton.LeftStick);
            Map(PadButtons.Start, HMButton.RightStick);
            Map(PadButtons.LeftThumb, HMButton.Guide);
            Map(PadButtons.RightThumb, HMButton.LeftTouchpad);
            Map(PadButtons.Guide, HMButton.Share);
            if (s.LeftTrigger >= PadControlInfo.TriggerThreshold) buttons |= HMButton.Back;
            if (s.RightTrigger >= PadControlInfo.TriggerThreshold) buttons |= HMButton.Start;
        }
        else
        {
            Map(PadButtons.Back, HMButton.Back);
            Map(PadButtons.Start, HMButton.Start);
            Map(PadButtons.LeftThumb, HMButton.LeftStick);
            Map(PadButtons.RightThumb, HMButton.RightStick);
            Map(PadButtons.Guide, HMButton.Guide);
            if (s.LeftTrigger >= PadControlInfo.TriggerThreshold) buttons |= HMButton.LeftTriggerClick;
            if (s.RightTrigger >= PadControlInfo.TriggerThreshold) buttons |= HMButton.RightTriggerClick;
        }

        var up = (held & PadButtons.DPadUp) != 0;
        var down = (held & PadButtons.DPadDown) != 0;
        var left = (held & PadButtons.DPadLeft) != 0;
        var right = (held & PadButtons.DPadRight) != 0;
        if (up && down) up = down = false;
        if (left && right) left = right = false;

        byte Pressure(PadButtons b) => (held & b) != 0 ? (byte)255 : (byte)0; // DualShock 3 buttons are analog
        var state = new HMGamepadState
        {
            Buttons = buttons,
            Hat = (up, down, left, right) switch
            {
                (true, _, true, _) => HMHat.NorthWest,
                (true, _, _, true) => HMHat.NorthEast,
                (_, true, true, _) => HMHat.SouthWest,
                (_, true, _, true) => HMHat.SouthEast,
                (true, _, _, _) => HMHat.North,
                (_, true, _, _) => HMHat.South,
                (_, _, true, _) => HMHat.West,
                (_, _, _, true) => HMHat.East,
                _ => HMHat.None,
            },
            Axes = new(),
            PressureA = Pressure(PadButtons.A),
            PressureB = Pressure(PadButtons.B),
            PressureX = Pressure(PadButtons.X),
            PressureY = Pressure(PadButtons.Y),
            PressureLeftBumper = Pressure(PadButtons.LeftShoulder),
            PressureRightBumper = Pressure(PadButtons.RightShoulder),
            PressureDpadUp = up ? (byte)255 : (byte)0,
            PressureDpadDown = down ? (byte)255 : (byte)0,
            PressureDpadLeft = left ? (byte)255 : (byte)0,
            PressureDpadRight = right ? (byte)255 : (byte)0,
        };

        // axes are 0..1, centre 0.5, Y pointing down
        static float Axis(int v) => Math.Clamp((v + 32768) / 65535f, 0f, 1f);
        var sticks = _profile!.Sticks;
        if (sticks.Count > 0)
        {
            state.Axes[sticks[0].XAxis] = Axis(s.LeftX);
            state.Axes[sticks[0].YAxis] = Axis(-s.LeftY);
        }
        if (sticks.Count > 1)
        {
            state.Axes[sticks[1].XAxis] = Axis(s.RightX);
            state.Axes[sticks[1].YAxis] = Axis(-s.RightY);
        }
        var triggers = _profile.Triggers;
        if (triggers.Count > 0) state.Axes[triggers[0].Axis] = s.LeftTrigger / 255f;
        if (triggers.Count > 1) state.Axes[triggers[1].Axis] = s.RightTrigger / 255f;

        pad.SubmitState(in state);
    }

    public void Disconnect()
    {
        var pad = _pad;
        _pad = null;
        UserIndex = null;
        _rumble = 0;
        _leftTrigger = _rightTrigger = null;
        pad?.Dispose();
    }

    public void Dispose() => Disconnect();

    /// <summary>Bit mask of the XInput slots in use.</summary>
    private static int XInputSlots()
    {
        var mask = 0;
        for (var i = 0; i < 4; i++)
        {
            if (XInputGetState(i, out _) == 0) mask |= 1 << i;
        }
        return mask;
    }

    [StructLayout(LayoutKind.Sequential, Size = 16)]
    private struct State { public uint Packet; }

    [DllImport("xinput1_4.dll")]
    private static extern int XInputGetState(int index, out State state);
}
