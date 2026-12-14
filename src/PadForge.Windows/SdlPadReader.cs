using PadForge.Core.Model;

namespace PadForge.Windows;

/// <summary>
/// Reads every non-XInput controller through SDL 3: PlayStation (DualShock 3/4, DualSense),
/// Nintendo (Switch Pro, Joy-Con) and generic DirectInput / HID pads. SDL maps them to the
/// positional Xbox layout (bottom button = A…). Devices without an SDL mapping are read as raw
/// joysticks with a common default layout.
/// <para>
/// Xbox / XInput pads are skipped here (they are read by <see cref="XInputReader"/>), as are
/// controllers created by ViGEmBus, so the virtual pad is never read back as a physical one.
/// All calls happen on the engine loop thread; no window or message loop is needed.
/// </para>
/// </summary>
public sealed class SdlPadReader : IDisposable
{
    private static readonly TimeSpan ScanInterval = TimeSpan.FromMilliseconds(500);

    private readonly Dictionary<uint, Device> _devices = new();
    private TimeSpan _nextScan;
    private bool _initialized;

    /// <summary>Null when SDL is running, otherwise why it is not (missing DLL…).</summary>
    public string? Error { get; private set; } = "SDL n'est pas encore initialisé.";

    /// <summary>Whether the gyroscopes are read (set on the loop thread).</summary>
    public bool GyroEnabled { get; set; }

    private readonly float[] _rates = new float[3];

    private volatile WheelSettings _wheel = new();

    /// <summary>How steering wheels are read (immutable: set from any thread).</summary>
    public WheelSettings Wheel { set => _wheel = value; }

    // Logitech wheels SDL does not always report as such
    private static readonly ushort[] LogitechWheels = { 0xC262, 0xC24F, 0xC266, 0xC267, 0xC26E, 0xC29B, 0xC299, 0xC29A };

    /// <summary>Buttons of the Logitech G920 / G29 family: paddles right then left, Menu, View, RSB, LSB, Xbox.</summary>
    private static readonly PadButtons[] LogitechButtons =
    {
        PadButtons.A, PadButtons.B, PadButtons.X, PadButtons.Y, PadButtons.RightShoulder, PadButtons.LeftShoulder,
        PadButtons.Start, PadButtons.Back, PadButtons.RightThumb, PadButtons.LeftThumb, PadButtons.Guide,
    };

    public bool Initialize()
    {
        if (_initialized) return true;
        try
        {
            SdlNative.SDL_SetHint("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS", "1");
            // Xbox pads stay on XInput (PadForge's own reader), so these back-ends are not needed.
            SdlNative.SDL_SetHint("SDL_JOYSTICK_RAWINPUT", "0");
            SdlNative.SDL_SetHint("SDL_JOYSTICK_WGI", "0");
            SdlNative.SDL_SetHint("SDL_JOYSTICK_GAMEINPUT", "0");
            SdlNative.SDL_SetHint("SDL_JOYSTICK_HIDAPI_XBOX", "0");
            if (!SdlNative.SDL_Init(SdlNative.SDL_INIT_GAMEPAD))
            {
                Error = "SDL_Init : " + SdlNative.LastError;
                return false;
            }
            // No event queue: state is read directly after SDL_UpdateGamepads.
            SdlNative.SDL_SetJoystickEventsEnabled(false);
            SdlNative.SDL_SetGamepadEventsEnabled(false);
            _initialized = true;
            Error = null;
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            Error = "SDL3.dll introuvable ou invalide : seules les manettes XInput sont lues.";
            return false;
        }
    }

    public void Poll(TimeSpan now, List<PhysicalPad> output)
    {
        if (!_initialized) return;
        SdlNative.SDL_UpdateGamepads(); // also detects plugged / unplugged devices

        if (now >= _nextScan)
        {
            _nextScan = now + ScanInterval;
            Rescan();
        }

        List<uint>? gone = null;
        foreach (var (id, d) in _devices)
        {
            if (d.Excluded) continue;
            if (!(d.IsGamepad ? SdlNative.SDL_GamepadConnected(d.Handle) : SdlNative.SDL_JoystickConnected(d.Handle)))
            {
                (gone ??= new()).Add(id);
                continue;
            }
            short[]? wheelAxes = null;
            var state = d.IsGamepad ? ReadGamepad(d.Handle) : d.IsWheel ? ReadWheel(d, out wheelAxes) : ReadJoystick(d);
            if (d.IsGamepad && now >= d.NextBattery)
            {
                d.NextBattery = now + TimeSpan.FromSeconds(5);
                var power = SdlNative.SDL_GetGamepadPowerInfo(d.Handle, out var percent);
                d.Battery = power is 1 or 3 && percent >= 0 ? new Battery(percent, Charging: power == 3) : null;
            }
            var gyro = default((float, float));
            if (d.HasGyro && d.GyroOn != GyroEnabled)
            {
                SdlNative.SDL_SetGamepadSensorEnabled(d.Handle, SdlNative.SensorGyro, GyroEnabled);
                d.GyroOn = GyroEnabled;
            }
            if (d.GyroOn && SdlNative.SDL_GetGamepadSensorData(d.Handle, SdlNative.SensorGyro, _rates, _rates.Length))
                gyro = (_rates[0], _rates[1]);
            output.Add(new PhysicalPad(d.Key, d.Name, d.Family, "SDL", state, d.InstancePath, d.ColorCode, d.Battery, d.HasGyro, gyro, wheelAxes));
        }
        if (gone is not null)
        {
            foreach (var id in gone) Close(id);
        }
    }

    /// <summary>Sets the motors of the pad with this key, for one second unless refreshed.</summary>
    public void Rumble(string key, byte large, byte small)
    {
        foreach (var d in _devices.Values)
        {
            if (d.Excluded || d.Key != key) continue;
            var (low, high) = ((ushort)(large * 257), (ushort)(small * 257));
            if (d.IsGamepad) SdlNative.SDL_RumbleGamepad(d.Handle, low, high, 1000);
            else SdlNative.SDL_RumbleJoystick(d.Handle, low, high, 1000);
        }
    }

    private void Rescan()
    {
        var ids = SdlNative.SDL_GetJoysticks(out var count);
        var present = new HashSet<uint>();
        try
        {
            unsafe
            {
                var p = (uint*)ids;
                for (var i = 0; i < count; i++) present.Add(p[i]);
            }
        }
        finally
        {
            if (ids != IntPtr.Zero) SdlNative.SDL_free(ids);
        }

        foreach (var id in _devices.Keys.Where(id => !present.Contains(id)).ToList()) Close(id);
        foreach (var id in present.Where(id => !_devices.ContainsKey(id)).OrderBy(id => id)) Open(id);
    }

    private void Open(uint id)
    {
        var path = SdlNative.Utf8(SdlNative.SDL_GetJoystickPathForID(id));
        var vendor = SdlNative.SDL_GetJoystickVendorForID(id);
        var product = SdlNative.SDL_GetJoystickProductForID(id);
        var isWheel = SdlNative.SDL_GetJoystickTypeForID(id) == SdlNative.JoystickTypeWheel
            || (vendor == 0x046D && LogitechWheels.Contains(product));
        var isGamepad = !isWheel && SdlNative.SDL_IsGamepad(id); // a wheel is read axis by axis
        var type = isGamepad ? SdlNative.SDL_GetGamepadTypeForID(id) : 0;

        var excluded =
            path.StartsWith("XInput", StringComparison.OrdinalIgnoreCase) // read by XInputReader
            || (type is SdlNative.TypeXbox360 or SdlNative.TypeXboxOne && !path.StartsWith(@"\\", StringComparison.Ordinal))
            || DeviceTree.IsViGEmDevice(path) // a ViGEmBus virtual pad (ours or another tool's)
            || DeviceTree.CanonicalInstanceId(path)?.StartsWith(@"HID\HIDCLASS\", StringComparison.OrdinalIgnoreCase) == true; // HIDMaestro
        if (excluded)
        {
            _devices[id] = Device.Skip;
            return;
        }

        var name = SdlNative.Utf8(isGamepad ? SdlNative.SDL_GetGamepadNameForID(id) : SdlNative.SDL_GetJoystickNameForID(id));
        if (string.IsNullOrWhiteSpace(name)) name = $"Manette {vendor:X4}:{product:X4}";
        var family = type switch
        {
            >= SdlNative.TypePs3 and <= SdlNative.TypePs5 => PadFamily.PlayStation,
            >= SdlNative.TypeSwitchPro and <= SdlNative.TypeLastNintendo => PadFamily.Nintendo,
            SdlNative.TypeXbox360 or SdlNative.TypeXboxOne => PadFamily.Xbox,
            _ => PadFamily.Generic,
        };

        var handle = isGamepad ? SdlNative.SDL_OpenGamepad(id) : SdlNative.SDL_OpenJoystick(id);
        if (handle == IntPtr.Zero)
        {
            _devices[id] = Device.Skip;
            return;
        }

        // stable key: vendor/product + rank among identical models
        var prefix = $"sdl:{vendor:x4}{product:x4}:";
        var rank = 0;
        while (_devices.Values.Any(d => d.Key == prefix + rank)) rank++;

        var device = new Device(handle, isGamepad, prefix + rank, isGamepad || isWheel ? name : name + " (générique)",
            isWheel && vendor == 0x046D ? PadFamily.Xbox : family)
        {
            IsWheel = isWheel,
            IsLogitech = vendor == 0x046D,
            InstancePath = DeviceTree.CanonicalInstanceId(path),
        };
        if (!isGamepad)
        {
            device.Axes = SdlNative.SDL_GetNumJoystickAxes(handle);
            device.Buttons = SdlNative.SDL_GetNumJoystickButtons(handle);
            device.Hats = SdlNative.SDL_GetNumJoystickHats(handle);
            device.Seen = new bool[Math.Max(0, device.Axes)];
        }
        device.HasGyro = isGamepad && SdlNative.SDL_GamepadHasSensor(handle, SdlNative.SensorGyro);
        _devices[id] = device;

        // DualSense and DualSense Edge
        if (device.IsDualSense = vendor == 0x054C && product is 0x0CE6 or 0x0DF2)
            Task.Run(() => device.ColorCode = DualSenseReader.ReadColorCode(path));
    }

    /// <summary>Colour of the light bar of the pad with this key (PlayStation pads; others ignore it).</summary>
    public void SetLight(string key, byte red, byte green, byte blue)
    {
        foreach (var d in _devices.Values)
        {
            if (!d.Excluded && d.IsGamepad && d.Key == key) SdlNative.SDL_SetGamepadLED(d.Handle, red, green, blue);
        }
    }

    /// <summary>Sets the adaptive triggers of the DualSense with this key; other pads are left alone.</summary>
    public void SetTriggers(string key, byte[] left, byte[] right)
    {
        foreach (var d in _devices.Values)
        {
            if (d.Excluded || !d.IsGamepad || !d.IsDualSense || d.Key != key) continue;
            var effect = EffectState(left, right);
            SdlNative.SDL_SendGamepadEffect(d.Handle, effect, effect.Length);
        }
    }

    /// <summary>SDL's DS5EffectsState_t with only the two trigger blocks declared valid.</summary>
    public static byte[] EffectState(byte[] left, byte[] right)
    {
        var effect = new byte[47];
        effect[0] = 0x04 | 0x08;
        right.CopyTo(effect, 10);
        left.CopyTo(effect, 21);
        return effect;
    }

    private void Close(uint id)
    {
        if (!_devices.Remove(id, out var d) || d.Excluded) return;
        if (d.IsGamepad) SdlNative.SDL_CloseGamepad(d.Handle);
        else SdlNative.SDL_CloseJoystick(d.Handle);
    }

    private static GamepadState ReadGamepad(IntPtr g)
    {
        var b = PadButtons.None;
        void Map(int sdl, PadButtons flag)
        {
            if (SdlNative.SDL_GetGamepadButton(g, sdl)) b |= flag;
        }
        Map(SdlNative.ButtonSouth, PadButtons.A);
        Map(SdlNative.ButtonEast, PadButtons.B);
        Map(SdlNative.ButtonWest, PadButtons.X);
        Map(SdlNative.ButtonNorth, PadButtons.Y);
        Map(SdlNative.ButtonBack, PadButtons.Back);
        Map(SdlNative.ButtonGuide, PadButtons.Guide);
        Map(SdlNative.ButtonStart, PadButtons.Start);
        Map(SdlNative.ButtonLeftStick, PadButtons.LeftThumb);
        Map(SdlNative.ButtonRightStick, PadButtons.RightThumb);
        Map(SdlNative.ButtonLeftShoulder, PadButtons.LeftShoulder);
        Map(SdlNative.ButtonRightShoulder, PadButtons.RightShoulder);
        Map(SdlNative.ButtonDPadUp, PadButtons.DPadUp);
        Map(SdlNative.ButtonDPadDown, PadButtons.DPadDown);
        Map(SdlNative.ButtonDPadLeft, PadButtons.DPadLeft);
        Map(SdlNative.ButtonDPadRight, PadButtons.DPadRight);

        return new GamepadState(b,
            Trigger(SdlNative.SDL_GetGamepadAxis(g, SdlNative.AxisLeftTrigger)),
            Trigger(SdlNative.SDL_GetGamepadAxis(g, SdlNative.AxisRightTrigger)),
            SdlNative.SDL_GetGamepadAxis(g, SdlNative.AxisLeftX),
            InvertY(SdlNative.SDL_GetGamepadAxis(g, SdlNative.AxisLeftY)),
            SdlNative.SDL_GetGamepadAxis(g, SdlNative.AxisRightX),
            InvertY(SdlNative.SDL_GetGamepadAxis(g, SdlNative.AxisRightY)));
    }

    /// <summary>Default layout for unmapped devices: axes LX LY RX RY LT RT, buttons A B X Y LB RB Back Start L3 R3 Guide, hat = D-pad.</summary>
    private static readonly PadButtons[] RawButtons =
    {
        PadButtons.A, PadButtons.B, PadButtons.X, PadButtons.Y, PadButtons.LeftShoulder, PadButtons.RightShoulder,
        PadButtons.Back, PadButtons.Start, PadButtons.LeftThumb, PadButtons.RightThumb, PadButtons.Guide,
    };

    private static GamepadState ReadJoystick(Device d, PadButtons[]? layout = null)
    {
        layout ??= RawButtons;
        var j = d.Handle;
        var b = PadButtons.None;
        for (var i = 0; i < Math.Min(d.Buttons, layout.Length); i++)
        {
            if (SdlNative.SDL_GetJoystickButton(j, i)) b |= layout[i];
        }
        if (d.Hats > 0)
        {
            var hat = SdlNative.SDL_GetJoystickHat(j, 0);
            if ((hat & SdlNative.HatUp) != 0) b |= PadButtons.DPadUp;
            if ((hat & SdlNative.HatDown) != 0) b |= PadButtons.DPadDown;
            if ((hat & SdlNative.HatLeft) != 0) b |= PadButtons.DPadLeft;
            if ((hat & SdlNative.HatRight) != 0) b |= PadButtons.DPadRight;
        }
        short Axis(int i) => i < d.Axes ? SdlNative.SDL_GetJoystickAxis(j, i) : (short)0;
        byte FullRange(int i) => i < d.Axes ? (byte)((SdlNative.SDL_GetJoystickAxis(j, i) + 32768) * 255 / 65535) : (byte)0;
        return new GamepadState(b, FullRange(4), FullRange(5), Axis(0), InvertY(Axis(1)), Axis(2), InvertY(Axis(3)));
    }

    private GamepadState ReadWheel(Device d, out short[] axes)
    {
        var j = d.Handle;
        var wheel = _wheel;
        axes = new short[d.Seen.Length];
        for (var i = 0; i < axes.Length; i++)
        {
            axes[i] = SdlNative.SDL_GetJoystickAxis(j, i);
            d.Seen[i] |= axes[i] != 0;
        }
        var buttons = ReadJoystick(d, d.IsLogitech ? LogitechButtons : RawButtons).Buttons;
        // Until it first moves, an axis may read 0, which is half pressed for a pedal: count it released.
        var values = axes;
        byte Pedal(PedalAxis p) => p.Axis >= 0 && p.Axis < d.Seen.Length && d.Seen[p.Axis] ? WheelSettings.Pedal(values, p) : (byte)0;
        return new GamepadState(buttons, Pedal(wheel.Brake), Pedal(wheel.Gas), wheel.Steer(axes), 0, 0, 0);
    }

    /// <summary>SDL triggers go 0..32767; XInput 0..255.</summary>
    private static byte Trigger(short v) => (byte)(Math.Max(0, (int)v) * 255 / 32767);

    /// <summary>SDL Y axes point down, XInput Y axes point up.</summary>
    private static short InvertY(short v) => (short)Math.Clamp(-(int)v, short.MinValue, short.MaxValue);

    public void Dispose()
    {
        if (!_initialized) return;
        foreach (var id in _devices.Keys.ToList()) Close(id);
        try
        {
            SdlNative.SDL_Quit();
        }
        catch
        {
            // ignore
        }
        _initialized = false;
    }

    private sealed class Device
    {
        public static readonly Device Skip = new(IntPtr.Zero, false, "", "", PadFamily.Generic) { Excluded = true };

        public Device(IntPtr handle, bool isGamepad, string key, string name, PadFamily family)
        {
            Handle = handle;
            IsGamepad = isGamepad;
            Key = key;
            Name = name;
            Family = family;
        }

        public IntPtr Handle { get; }
        public bool IsGamepad { get; }
        public string Key { get; }
        public string Name { get; }
        public PadFamily Family { get; }
        public string? InstancePath { get; init; }
        public volatile string? ColorCode; // filled in the background
        public bool IsDualSense { get; set; }
        public bool IsWheel { get; init; }
        public bool IsLogitech { get; init; }
        public bool[] Seen { get; set; } = Array.Empty<bool>();
        public bool HasGyro { get; set; }
        public bool GyroOn { get; set; }
        public Battery? Battery { get; set; }
        public TimeSpan NextBattery { get; set; }
        public bool Excluded { get; private init; }
        public int Axes { get; set; }
        public int Buttons { get; set; }
        public int Hats { get; set; }
    }
}
