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

    private Dictionary<Binding, Binding[]> _targetsBySource = new();
    private readonly HashSet<Binding> _activeSources = new();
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
    private static readonly TimeSpan CursorInterval = TimeSpan.FromMilliseconds(4);
    private short _padLX, _padLY, _padRX, _padRY;

    // physical pad → virtual pad passthrough
    private GamepadState _physicalState;
    private HashSet<PadControl> _remappedPadControls = new();
    private bool _leftStickRemapped, _rightStickRemapped;
    private TimeSpan? _lastCursorTime;
    private double _cursorRemX, _cursorRemY;

    private Action<Binding>? _capture;

    public RemapEngine(IOutputInjector output) => _output = output;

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

    public bool UsesMouseStick
    {
        get { lock (_gate) return Running && _profile!.MouseStick.Enabled; }
    }

    /// <summary>True when a physical stick moves the cursor (our own injected motion must then be ignored).</summary>
    public bool UsesPadMouse
    {
        get { lock (_gate) return Running && _profile!.PadMouse.Enabled; }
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
            _targetsBySource = BuildIndex(_profile);
            _remappedPadControls = _targetsBySource.Keys.Where(b => b.Type == BindingType.Pad).Select(b => b.Pad!.Value).ToHashSet();
            // a stick stops being copied as soon as one of its directions is remapped
            _leftStickRemapped = Enum.GetValues<StickDirection>().Any(d => _remappedPadControls.Contains(PadControlInfo.StickControl(StickSide.Left, d)));
            _rightStickRemapped = Enum.GetValues<StickDirection>().Any(d => _remappedPadControls.Contains(PadControlInfo.StickControl(StickSide.Right, d)));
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
        lock (_gate) _capture = null;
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

        if (!Running || !_targetsBySource.ContainsKey(source))
            return _blockedKeys.Contains(key);

        if (!isRepeat) HandleSource(source, true);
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
            if (down && TryCapture(source, ref after))
            {
                _blockedMouse.Add(button);
                block = true;
            }
            else if (!down)
            {
                HandleSource(source, false);
                block = _blockedMouse.Remove(button);
            }
            else if (Running && _targetsBySource.ContainsKey(source))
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
    public void OnPhysicalPad(in GamepadState state)
    {
        Action? after = null;
        lock (_gate)
        {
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
                    if (TryCapture(source, ref after)) continue;
                    if (Running) HandleSource(source, true);
                }
                else
                {
                    _physicalPadActive.Remove(control);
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

    /// <summary>Physical stick → relative cursor motion, sent at most every <see cref="CursorInterval"/>.</summary>
    private void MoveCursorLocked(TimeSpan now)
    {
        if (!Running || !_profile!.PadMouse.Enabled)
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

        var settings = _profile.PadMouse;
        var (sx, sy) = settings.Stick == StickSide.Left ? (_padLX, _padLY) : (_padRX, _padRY);
        var x = sx / 32767.0;
        var y = sy / 32767.0;
        var magnitude = Math.Min(1.0, Math.Sqrt(x * x + y * y));
        var deadzone = Math.Clamp(settings.Deadzone, 0, 0.6);
        if (magnitude <= deadzone)
        {
            _cursorRemX = _cursorRemY = 0;
            return;
        }

        var scaled = Math.Pow((magnitude - deadzone) / (1 - deadzone), Math.Clamp(settings.Curve, 1, 3));
        var distance = Math.Clamp(settings.Speed, 100, 5000) * scaled * dt;
        // stick up is positive, screen up is negative
        _cursorRemX += distance * x / magnitude;
        _cursorRemY += distance * (settings.InvertY ? y : -y) / magnitude;

        var dx = (int)Math.Truncate(_cursorRemX);
        var dy = (int)Math.Truncate(_cursorRemY);
        _cursorRemX -= dx;
        _cursorRemY -= dy;
        if (dx != 0 || dy != 0) _output.MouseMove(dx, dy);
    }

    // ------------------------------------------------------------------ internals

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

    private void HandleSource(Binding source, bool down)
    {
        if (down)
        {
            if (!_targetsBySource.TryGetValue(source, out var targets) || !_activeSources.Add(source)) return;
            foreach (var t in targets) Press(t);
        }
        else
        {
            if (!_activeSources.Remove(source)) return;
            if (!_targetsBySource.TryGetValue(source, out var targets)) return;
            foreach (var t in targets) Release(t);
        }
        RecomputeVirtualLocked();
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
                if (PadControlInfo.ToButton(control) is { } b && (p.Buttons & b) != 0 && !_remappedPadControls.Contains(control))
                    buttons |= b;
            }
            if (!_remappedPadControls.Contains(PadControl.LeftTrigger)) lt = Math.Max(lt, p.LeftTrigger);
            if (!_remappedPadControls.Contains(PadControl.RightTrigger)) rt = Math.Max(rt, p.RightTrigger);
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

    private bool StickRemapped(StickSide side) => side == StickSide.Left ? _leftStickRemapped : _rightStickRemapped;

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

    public static short ToAxis(double value)
    {
        var v = Math.Clamp(value, -1.0, 1.0);
        return (short)Math.Round(v * 32767);
    }

    private static Dictionary<Binding, Binding[]> BuildIndex(Profile? profile)
    {
        if (profile is null) return new();
        return profile.Mappings
            .Where(m => m.Source.IsValid && m.Target.IsValid)
            .GroupBy(m => m.Source.Normalize())
            .ToDictionary(g => g.Key, g => g.Select(m => m.Target.Normalize()).Distinct().ToArray());
    }
}
