using PadForge.Core.Model;

namespace PadForge.Core.Engine;

/// <summary>
/// Platform-independent remapping core. Device adapters feed it physical events
/// (<see cref="OnKey"/>, <see cref="OnMouseButton"/>, <see cref="OnMouseMove"/>,
/// <see cref="OnPhysicalPad"/>) and call <see cref="Tick"/> periodically; the engine
/// drives the keyboard/mouse injector and computes the virtual pad state.
/// All public members are thread-safe.
/// </summary>
public sealed class RemapEngine
{
    private static readonly PadControl[] AllPadControls = Enum.GetValues<PadControl>();
    private const double Diagonal = 0.70710678118654757;

    private readonly object _gate = new();
    private readonly IOutputInjector _output;

    private Profile? _profile;
    private Hotkey? _hotkey;
    private bool _suspended;

    private static readonly Dictionary<PadControl, Binding> PadBindings = AllPadControls.ToDictionary(c => c, Binding.OfPad);

    /// <summary>What one input does in one layer.</summary>
    private sealed record LayerAction(Binding[] Targets, MacroEvent[][] Macros, (Binding Target, int Hz)[] Turbos);

    private sealed class RunningTurbo
    {
        public required Binding Source;
        public required Binding Target;
        public TimeSpan Half;
        public TimeSpan? NextToggle;
        public bool Down = true;
    }

    private sealed class RunningMacro
    {
        public required MacroEvent[] Events;
        public TimeSpan? Start;
        public int Next;
    }

    private Dictionary<Binding, LayerAction> _base = new();
    private Dictionary<Binding, LayerAction> _shifted = new();
    private Binding? _shiftSource;
    private bool _shiftHeld;
    private readonly List<RunningMacro> _macros = new();
    private readonly List<RunningTurbo> _turbos = new();
    // the targets pressed by each held input: a layer change must not alter what its release lets go
    private readonly Dictionary<Binding, Binding[]> _activeSources = new();
    private readonly Dictionary<Binding, int> _targetCounts = new();

    private readonly HashSet<VirtualKey> _keysDown = new();
    private readonly HashSet<VirtualKey> _blockedKeys = new();
    private readonly HashSet<MouseButton> _blockedMouse = new();
    private readonly HashSet<PadControl> _physicalPadActive = new();
    private VirtualKey? _hotkeyHeld;

    private readonly MouseStickProcessor _mouseStick = new();
    private double _mouseX, _mouseY;
    private GamepadState _virtual;

    // physical stick → cursor
    private static readonly TimeSpan CursorInterval = TimeSpan.FromMilliseconds(1);
    private short _padLX, _padLY, _padRX, _padRY;

    // physical pad → virtual pad passthrough
    private GamepadState _physicalState;
    private TimeSpan? _lastCursorTime;
    private double _cursorRemX, _cursorRemY;

    private Action<Binding>? _capture;
    private (Action<Binding, bool> Input, Action Stop)? _recording;

    // Back + D-pad left / right changes profile
    private PadButtons _lastArrows, _swallowed;
    private double _gyroPitch, _gyroYaw; // rad/s
    private const double GyroNoise = 0.03; // rad/s: a pad lying still is never exactly at zero

    public RemapEngine(IOutputInjector output) => _output = output;

    /// <summary>Set by the host to tick at once instead of at its next period. Called under the engine lock: only signal.</summary>
    public Action? InputChanged { get; set; }

    /// <summary>Whether Back + D-pad left / right asks for the previous / next profile.</summary>
    public bool PadProfileSwitch { get; set; }

    /// <summary>Raised (outside the internal lock) with -1 or +1.</summary>
    public event Action<int>? ProfileStepRequested;

    /// <summary>Raised (outside the internal lock) when remapping is suspended or resumed.</summary>
    public event Action<bool>? SuspendedChanged;

    public bool IsSuspended { get { lock (_gate) return _suspended; } }

    public Profile? ActiveProfile { get { lock (_gate) return _profile; } }

    public GamepadState VirtualState { get { lock (_gate) return _virtual; } }

    /// <summary>True when the engine currently produces output (a profile is loaded and not suspended).</summary>
    public bool IsRunning { get { lock (_gate) return Running; } }

    /// <summary>True when mouse motion should be swallowed instead of moving the cursor.</summary>
    public bool ShouldBlockMouseMovement
    {
        get { lock (_gate) return Running && _profile!.MouseStick.Enabled && _profile.Blocking.BlockMouseMovement; }
    }

    /// <summary>A macro or a turbo is playing: <see cref="Tick"/> must keep its pace.</summary>
    public bool HasTimers { get { lock (_gate) return _macros.Count > 0 || _turbos.Count > 0; } }

    public bool UsesMouseStick
    {
        get { lock (_gate) return Running && _profile!.MouseStick.Enabled; }
    }

    /// <summary>True when a physical stick moves the cursor (our own injected motion must then be ignored).</summary>
    public bool UsesPadMouse
    {
        get { lock (_gate) return Running && (_profile!.PadMouse.Enabled || _profile.Gyro.Enabled); }
    }

    private bool Running => _profile is not null && !_suspended;

    // ------------------------------------------------------------------ configuration

    /// <summary>Loads a profile (or none). Every emulated input is released first.</summary>
    public void SetProfile(Profile? profile)
    {
        lock (_gate)
        {
            ReleaseAllLocked();
            _profile = profile?.Clone();
            _base = BuildIndex(_profile, shifted: false);
            _shifted = BuildIndex(_profile, shifted: true);
            _shiftSource = _profile?.Shift?.Normalize();
            _mouseStick.Configure(_profile?.MouseStick ?? new MouseStickSettings());
        }
    }

    public void SetHotkey(Hotkey? hotkey)
    {
        lock (_gate) _hotkey = hotkey;
    }

    public void SetSuspended(bool suspended)
    {
        bool changed;
        lock (_gate) changed = SetSuspendedLocked(suspended);
        if (changed) SuspendedChanged?.Invoke(suspended);
    }

    public void ToggleSuspended()
    {
        bool now;
        lock (_gate)
        {
            now = !_suspended;
            SetSuspendedLocked(now);
        }
        SuspendedChanged?.Invoke(now);
    }

    /// <summary>Releases every emulated key/button and centres the virtual pad.</summary>
    public void ReleaseAll()
    {
        lock (_gate) ReleaseAllLocked();
    }

    /// <summary>
    /// The next physical key, mouse button or pad control pressed is consumed and reported
    /// to <paramref name="onCaptured"/> instead of being remapped (used by the editor).
    /// </summary>
    public void BeginCapture(Action<Binding> onCaptured)
    {
        lock (_gate) _capture = onCaptured;
    }

    public void CancelCapture()
    {
        lock (_gate)
        {
            _capture = null;
            _recording = null;
        }
    }

    /// <summary>
    /// Until <see cref="CancelCapture"/>, every key, mouse button and pad button pressed is consumed and reported
    /// to <paramref name="input"/> (true = pressed). Escape calls <paramref name="stop"/>.
    /// </summary>
    public void BeginRecording(Action<Binding, bool> input, Action stop)
    {
        lock (_gate) _recording = (input, stop);
    }

    /// <summary>Latest gyroscope rates of the physical pad, in radians per second.</summary>
    public void OnGyro(double pitch, double yaw)
    {
        lock (_gate) (_gyroPitch, _gyroYaw) = (pitch, yaw);
    }

    // ------------------------------------------------------------------ physical inputs

    /// <summary>Physical key event. Returns true when the event must be hidden from other applications.</summary>
    public bool OnKey(VirtualKey key, bool down)
    {
        Action? after = null;
        bool block;
        lock (_gate)
        {
            block = OnKeyLocked(key, down, ref after);
        }
        after?.Invoke();
        return block;
    }

    private bool OnKeyLocked(VirtualKey key, bool down, ref Action? after)
    {
        var isRepeat = false;
        if (down) isRepeat = !_keysDown.Add(key);
        else _keysDown.Remove(key);

        // Global toggle shortcut: always handled, even while suspended.
        if (_hotkeyHeld == key)
        {
            if (!down) _hotkeyHeld = null;
            return true;
        }
        if (down && !isRepeat && _hotkey is { } hk && hk.Key == key && ModifiersMatch(hk))
        {
            _hotkeyHeld = key;
            var now = !_suspended;
            SetSuspendedLocked(now);
            after = () => SuspendedChanged?.Invoke(now);
            return true;
        }

        var source = Binding.OfKey(key);
        if (_recording is { } recording)
        {
            if (down)
            {
                if (isRepeat) return _blockedKeys.Contains(key);
                _blockedKeys.Add(key);
                after = key == VirtualKey.Escape ? recording.Stop : () => recording.Input(source, true);
                return true;
            }
            if (key != VirtualKey.Escape) after = () => recording.Input(source, false);
        }
        if (down && !isRepeat && TryCapture(source, ref after))
        {
            _blockedKeys.Add(key);
            return true;
        }

        if (!down)
        {
            HandleSource(source, false);
            return _blockedKeys.Remove(key);
        }

        // a repeat must not start hiding a key that applications already saw go down
        if (isRepeat || !Running || !IsMapped(source))
            return _blockedKeys.Contains(key);

        HandleSource(source, true);
        if (_profile!.Blocking.BlockMappedKeys)
        {
            _blockedKeys.Add(key);
            return true;
        }
        return _blockedKeys.Contains(key);
    }

    /// <summary>Physical mouse button event. Returns true when the event must be hidden.</summary>
    public bool OnMouseButton(MouseButton button, bool down)
    {
        Action? after = null;
        bool block;
        lock (_gate)
        {
            var source = Binding.OfMouse(button);
            if (_recording is { } recording)
            {
                after = () => recording.Input(source, down);
            }
            if (_recording is not null && down)
            {
                _blockedMouse.Add(button);
                block = true;
            }
            else if (down && TryCapture(source, ref after))
            {
                _blockedMouse.Add(button);
                block = true;
            }
            else if (!down)
            {
                HandleSource(source, false);
                block = _blockedMouse.Remove(button);
            }
            else if (Running && IsMapped(source))
            {
                HandleSource(source, true);
                block = _profile!.Blocking.BlockMappedMouseButtons;
                if (block) _blockedMouse.Add(button);
            }
            else
            {
                block = false;
            }
        }
        after?.Invoke();
        return block;
    }

    /// <summary>Relative mouse motion. Returns true when the motion must be hidden.</summary>
    public bool OnMouseMove(int dx, int dy, TimeSpan now)
    {
        lock (_gate)
        {
            if (!Running || !_profile!.MouseStick.Enabled) return false;
            _mouseStick.AddMovement(dx, dy, now);
            return _profile.Blocking.BlockMouseMovement;
        }
    }

    /// <summary>
    /// Latest merged state of the physical pads (pass <see cref="GamepadState.Neutral"/> on
    /// disconnection: every control it was holding is released).
    /// </summary>
    public void OnPhysicalPad(in GamepadState raw)
    {
        Action? after = null;
        lock (_gate)
        {
            var state = raw;
            if (_profile is not null)
            {
                var (lx, ly) = Deadzone(raw.LeftX, raw.LeftY, _profile.LeftDeadzone);
                var (rx, ry) = Deadzone(raw.RightX, raw.RightY, _profile.RightDeadzone);
                state = raw with { LeftX = lx, LeftY = ly, RightX = rx, RightY = ry };
            }
            if (PadProfileSwitch)
            {
                var arrows = raw.Buttons & (PadButtons.DPadLeft | PadButtons.DPadRight);
                var pressed = arrows & ~_lastArrows;
                _lastArrows = arrows;
                _swallowed &= arrows; // until released
                if (pressed != 0 && (raw.Buttons & PadButtons.Back) != 0 && _recording is null)
                {
                    _swallowed |= pressed; // neither the game nor the mappings see this arrow
                    var step = (pressed & PadButtons.DPadRight) != 0 ? 1 : -1;
                    after = () => ProfileStepRequested?.Invoke(step);
                }
                state = state with { Buttons = state.Buttons & ~_swallowed };
            }
            _physicalState = state;
            _padLX = state.LeftX; _padLY = state.LeftY;
            _padRX = state.RightX; _padRY = state.RightY;
            foreach (var control in AllPadControls)
            {
                var active = PadControlInfo.IsActive(control, state);
                var was = _physicalPadActive.Contains(control);
                if (active == was) continue;

                var source = Binding.OfPad(control);
                if (active)
                {
                    _physicalPadActive.Add(control);
                    if (Record(control, true, ref after)) continue;
                    if (TryCapture(source, ref after)) continue;
                    if (Running) HandleSource(source, true);
                }
                else
                {
                    _physicalPadActive.Remove(control);
                    Record(control, false, ref after);
                    HandleSource(source, false);
                }
            }
        }
        after?.Invoke();
    }

    /// <summary>Advances time-based processing (mouse stick) and returns the virtual pad state.</summary>
    public GamepadState Tick(TimeSpan now)
    {
        lock (_gate)
        {
            RunMacrosLocked(now);
            RunTurbosLocked(now);
            if (Running && _profile!.MouseStick.Enabled)
            {
                (_mouseX, _mouseY) = _mouseStick.Update(now);
            }
            else
            {
                _mouseX = _mouseY = 0;
            }
            MoveCursorLocked(now);
            RecomputeVirtualLocked();
            return _virtual;
        }
    }

    /// <summary>Physical stick and gyroscope → relative cursor motion, sent at most every <see cref="CursorInterval"/>.</summary>
    private void MoveCursorLocked(TimeSpan now)
    {
        if (!Running || !(_profile!.PadMouse.Enabled || _profile.Gyro.Enabled))
        {
            _lastCursorTime = null;
            _cursorRemX = _cursorRemY = 0;
            return;
        }
        if (_lastCursorTime is not { } last)
        {
            _lastCursorTime = now;
            return;
        }
        var elapsed = now - last;
        if (elapsed < CursorInterval) return;
        _lastCursorTime = now;
        var dt = Math.Min(elapsed.TotalSeconds, 0.05);

        var (mx, my) = StickMotion(dt);
        var (gx, gy) = GyroMotion(dt);
        mx += gx;
        my += gy;
        if (mx == 0 && my == 0)
        {
            _cursorRemX = _cursorRemY = 0;
            return;
        }
        _cursorRemX += mx;
        _cursorRemY += my;

        var dx = (int)Math.Truncate(_cursorRemX);
        var dy = (int)Math.Truncate(_cursorRemY);
        _cursorRemX -= dx;
        _cursorRemY -= dy;
        if (dx != 0 || dy != 0) _output.MouseMove(dx, dy);
    }

    private (double X, double Y) StickMotion(double dt)
    {
        var settings = _profile!.PadMouse;
        if (!settings.Enabled) return default;
        var (sx, sy) = settings.Stick == StickSide.Left ? (_padLX, _padLY) : (_padRX, _padRY);
        var x = sx / 32767.0;
        var y = sy / 32767.0;
        var magnitude = Math.Min(1.0, Math.Sqrt(x * x + y * y));
        var deadzone = Math.Clamp(settings.Deadzone, 0, 0.6);
        if (magnitude <= deadzone) return default;

        var scaled = Math.Pow((magnitude - deadzone) / (1 - deadzone), Math.Clamp(settings.Curve, 1, 3));
        var distance = Math.Clamp(settings.Speed, 100, 5000) * scaled * dt;
        // stick up is positive, screen up is negative
        return (distance * x / magnitude, distance * (settings.InvertY ? y : -y) / magnitude);
    }

    private (double X, double Y) GyroMotion(double dt)
    {
        var settings = _profile!.Gyro;
        if (!settings.Enabled || (settings.HoldControl is { } hold && !_physicalPadActive.Contains(hold))) return default;
        var speed = Math.Sqrt(_gyroPitch * _gyroPitch + _gyroYaw * _gyroYaw);
        if (speed <= GyroNoise) return default;
        var pixels = settings.Sensitivity * (180 / Math.PI) * dt * (speed - GyroNoise) / speed;
        // turning left and tilting up are positive; screen right and down are
        return (-_gyroYaw * pixels, (settings.InvertY ? _gyroPitch : -_gyroPitch) * pixels);
    }

    // ------------------------------------------------------------------ internals

    private bool Record(PadControl control, bool down, ref Action? after)
    {
        // sticks drift: they are not recorded
        if (_recording is not { } recording || control >= PadControl.LeftStickUp) return false;
        var input = PadBindings[control];
        after += () => recording.Input(input, down);
        return true;
    }

    private bool TryCapture(Binding source, ref Action? after)
    {
        if (_capture is not { } capture) return false;
        _capture = null;
        after = () => capture(source);
        return true;
    }

    private bool ModifiersMatch(Hotkey hk)
    {
        var ctrl = _keysDown.Contains(VirtualKey.LControl) || _keysDown.Contains(VirtualKey.RControl);
        var alt = _keysDown.Contains(VirtualKey.LAlt) || _keysDown.Contains(VirtualKey.RAlt);
        var shift = _keysDown.Contains(VirtualKey.LShift) || _keysDown.Contains(VirtualKey.RShift);
        return ctrl == hk.Ctrl && alt == hk.Alt && shift == hk.Shift;
    }

    private bool SetSuspendedLocked(bool suspended)
    {
        if (_suspended == suspended) return false;
        _suspended = suspended;
        ReleaseAllLocked();
        return true;
    }

    private bool IsMapped(Binding source) => source == _shiftSource || Resolve(source) is not null;

    private LayerAction? Resolve(Binding source) =>
        _shiftHeld && _shifted.TryGetValue(source, out var shifted) ? shifted : _base.GetValueOrDefault(source);

    private void HandleSource(Binding source, bool down)
    {
        if (source == _shiftSource)
        {
            if (down && !Running) return;
            _shiftHeld = down;
        }
        else if (down)
        {
            if (_activeSources.ContainsKey(source) || Resolve(source) is not { } action) return;
            _activeSources.Add(source, action.Targets);
            foreach (var t in action.Targets) Press(t);
            foreach (var (target, hz) in action.Turbos)
            {
                Press(target);
                _turbos.Add(new RunningTurbo { Source = source, Target = target, Half = TimeSpan.FromSeconds(0.5 / hz) });
            }
            foreach (var events in action.Macros)
            {
                // runs once to the end; pressing again meanwhile does nothing
                if (!_macros.Any(m => m.Events == events)) _macros.Add(new RunningMacro { Events = events });
            }
        }
        else
        {
            if (!_activeSources.Remove(source, out var targets)) return;
            foreach (var t in targets) Release(t);
            foreach (var turbo in _turbos.Where(t => t.Source == source && t.Down)) Release(turbo.Target);
            _turbos.RemoveAll(t => t.Source == source);
        }
        RecomputeVirtualLocked();
        InputChanged?.Invoke();
    }

    private void RunMacrosLocked(TimeSpan now)
    {
        for (var i = _macros.Count - 1; i >= 0; i--)
        {
            var macro = _macros[i];
            macro.Start ??= now;
            while (macro.Next < macro.Events.Length && macro.Events[macro.Next].At <= now - macro.Start.Value)
            {
                var e = macro.Events[macro.Next++];
                if (e.Down) Press(e.Output);
                else Release(e.Output);
            }
            if (macro.Next == macro.Events.Length) _macros.RemoveAt(i);
        }
    }

    private void RunTurbosLocked(TimeSpan now)
    {
        foreach (var turbo in _turbos)
        {
            turbo.NextToggle ??= now + turbo.Half;
            if (now < turbo.NextToggle) continue;
            turbo.NextToggle = now + turbo.Half;
            turbo.Down = !turbo.Down;
            if (turbo.Down) Press(turbo.Target);
            else Release(turbo.Target);
        }
    }

    /// <summary>A control with its own role in the current layer is not copied by pad → pad.</summary>
    private bool IsRemapped(PadControl control)
    {
        var b = PadBindings[control];
        return _base.ContainsKey(b) || (_shiftHeld && _shifted.ContainsKey(b)) || b == _shiftSource || _activeSources.ContainsKey(b);
    }

    private void Press(Binding target)
    {
        _targetCounts.TryGetValue(target, out var count);
        _targetCounts[target] = count + 1;
        if (count > 0) return;
        switch (target.Type)
        {
            case BindingType.Key: _output.KeyDown(target.Key!.Value); break;
            case BindingType.Mouse: _output.MouseDown(target.Mouse!.Value); break;
        }
    }

    private void Release(Binding target)
    {
        if (!_targetCounts.TryGetValue(target, out var count)) return;
        if (count > 1)
        {
            _targetCounts[target] = count - 1;
            return;
        }
        _targetCounts.Remove(target);
        switch (target.Type)
        {
            case BindingType.Key: _output.KeyUp(target.Key!.Value); break;
            case BindingType.Mouse: _output.MouseUp(target.Mouse!.Value); break;
        }
    }

    private void ReleaseAllLocked()
    {
        foreach (var target in _targetCounts.Keys.ToList())
        {
            switch (target.Type)
            {
                case BindingType.Key: _output.KeyUp(target.Key!.Value); break;
                case BindingType.Mouse: _output.MouseUp(target.Mouse!.Value); break;
            }
        }
        _targetCounts.Clear();
        _activeSources.Clear();
        _macros.Clear();
        _turbos.Clear();
        _shiftHeld = false;
        _mouseStick.Reset();
        _mouseX = _mouseY = 0;
        _lastCursorTime = null;
        _cursorRemX = _cursorRemY = 0;
        _virtual = GamepadState.Neutral;
    }

    private bool IsTargetHeld(PadControl c) => _targetCounts.ContainsKey(Binding.OfPad(c));

    private void RecomputeVirtualLocked()
    {
        var buttons = PadButtons.None;
        foreach (var (target, _) in _targetCounts)
        {
            if (target.Type == BindingType.Pad && PadControlInfo.ToButton(target.Pad!.Value) is { } b)
                buttons |= b;
        }

        var (lx, ly) = DigitalStick(PadControl.LeftStickLeft, PadControl.LeftStickRight, PadControl.LeftStickDown, PadControl.LeftStickUp);
        var (rx, ry) = DigitalStick(PadControl.RightStickLeft, PadControl.RightStickRight, PadControl.RightStickDown, PadControl.RightStickUp);
        byte lt = IsTargetHeld(PadControl.LeftTrigger) ? (byte)255 : (byte)0;
        byte rt = IsTargetHeld(PadControl.RightTrigger) ? (byte)255 : (byte)0;

        // pad → pad: copy every physical control that is not remapped (analog for sticks and triggers)
        if (Running && _profile!.PadToPad.Enabled)
        {
            var p = _physicalState;
            foreach (var control in AllPadControls)
            {
                if (PadControlInfo.ToButton(control) is { } b && (p.Buttons & b) != 0 && !IsRemapped(control))
                    buttons |= b;
            }
            if (!IsRemapped(PadControl.LeftTrigger)) lt = Math.Max(lt, p.LeftTrigger);
            if (!IsRemapped(PadControl.RightTrigger)) rt = Math.Max(rt, p.RightTrigger);
            if (!StickRemapped(StickSide.Left))
            {
                lx += p.LeftX / 32767.0;
                ly += p.LeftY / 32767.0;
            }
            if (!StickRemapped(StickSide.Right))
            {
                rx += p.RightX / 32767.0;
                ry += p.RightY / 32767.0;
            }
        }

        if (_profile?.MouseStick.Stick == StickSide.Left)
        {
            lx += _mouseX; ly += _mouseY;
        }
        else
        {
            rx += _mouseX; ry += _mouseY;
        }

        _virtual = new GamepadState(buttons, lt, rt, ToAxis(lx), ToAxis(ly), ToAxis(rx), ToAxis(ry));
    }

    // a stick stops being copied as soon as one of its directions is remapped
    private bool StickRemapped(StickSide side) =>
        IsRemapped(PadControlInfo.StickControl(side, StickDirection.Up)) || IsRemapped(PadControlInfo.StickControl(side, StickDirection.Left)) ||
        IsRemapped(PadControlInfo.StickControl(side, StickDirection.Down)) || IsRemapped(PadControlInfo.StickControl(side, StickDirection.Right));

    private (double X, double Y) DigitalStick(PadControl left, PadControl right, PadControl down, PadControl up)
    {
        double x = (IsTargetHeld(right) ? 1 : 0) - (IsTargetHeld(left) ? 1 : 0);
        double y = (IsTargetHeld(up) ? 1 : 0) - (IsTargetHeld(down) ? 1 : 0);
        if (x != 0 && y != 0)
        {
            x *= Diagonal;
            y *= Diagonal;
        }
        return (x, y);
    }

    /// <summary>Round deadzone; the travel left outside it is stretched back to the full range.</summary>
    public static (short X, short Y) Deadzone(short x, short y, double deadzone)
    {
        if (deadzone <= 0) return (x, y);
        double fx = x / 32767.0, fy = y / 32767.0;
        var length = Math.Sqrt(fx * fx + fy * fy);
        if (length <= deadzone) return (0, 0);
        var scale = (length - deadzone) / (1 - deadzone) / length;
        return (Full(fx * scale, x), Full(fy * scale, y));

        // ToAxis stops at -32767, sticks go to -32768
        static short Full(double v, short raw) => v <= -1 ? short.MinValue : raw == 0 ? (short)0 : ToAxis(v);
    }

    public static short ToAxis(double value)
    {
        var v = Math.Clamp(value, -1.0, 1.0);
        return (short)Math.Round(v * 32767);
    }

    private static Dictionary<Binding, LayerAction> BuildIndex(Profile? profile, bool shifted)
    {
        if (profile is null) return new();
        return profile.Mappings
            .Where(m => m.Shifted == shifted && m.Source.IsValid && m.Target.IsValid)
            .GroupBy(m => m.Source.Normalize())
            .ToDictionary(g => g.Key, g => new LayerAction(
                g.Where(m => m.Macro is null && m.TurboHz <= 0).Select(m => m.Target.Normalize()).Distinct().ToArray(),
                g.Where(m => m.Macro is not null).Select(m => MacroTimeline.Build(m.Macro!)).ToArray(),
                g.Where(m => m.Macro is null && m.TurboHz > 0)
                    .Select(m => (m.Target.Normalize(), Math.Min(m.TurboHz, Mapping.MaxTurboHz))).Distinct().ToArray()));
    }
}
