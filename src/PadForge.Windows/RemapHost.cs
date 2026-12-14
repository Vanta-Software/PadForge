using System.Diagnostics;
using System.Runtime;
using Nefarius.ViGEm.Client.Exceptions;
using PadForge.Core.Engine;
using PadForge.Core.Model;

namespace PadForge.Windows;

public enum VirtualPadStatus
{
    /// <summary>The active profile does not use the virtual pad.</summary>
    NotNeeded,
    Connecting,
    Connected,
    /// <summary>ViGEmBus is not installed.</summary>
    DriverMissing,
    /// <summary>The chosen controller needs PadForge to run as administrator.</summary>
    ElevationRequired,
    Error,
}

/// <summary>
/// Wires the platform adapters to the <see cref="RemapEngine"/>: input hooks, controller polling
/// (XInput + SDL for every other controller), SendInput output and the ViGEm virtual pad
/// (Xbox 360 or DualShock 4), all driven by a loop thread that runs every millisecond (every 8 ms with no
/// controller at all), and at once on a key or mouse button.
/// Guarantees that every emulated input is released and the virtual pad centred on profile
/// change, suspension, pad disconnection and shutdown.
/// </summary>
public sealed class RemapHost : IDisposable
{
    private static readonly TimeSpan PadRetryDelay = TimeSpan.FromSeconds(5);

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly AutoResetEvent _wake = new(false);
    private readonly SendInputInjector _injector = new();
    private readonly XInputReader _xinput = new();
    private readonly SdlPadReader _sdl = new();
    private readonly List<PhysicalPad> _padsBuffer = new();
    private readonly Func<VirtualPadType, IVirtualPad> _padFactory;
    private volatile string? _physicalKey;
    private volatile int _virtualType; // VirtualPadType
    private InputHookThread? _hooks;
    private Thread? _loop;
    private volatile bool _running;
    private volatile bool _wantPad;
    private volatile bool _replacePad;

    private readonly PadHidingService _hiding;
    private readonly HashSet<string> _hideSession = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool _hidePads;
    private volatile bool _hideReset;
    private bool _hidingRequested;

    private IVirtualPad? _pad;
    private TimeSpan _nextPadAttempt;
    private bool[] _physicalAtPadConnect = new bool[XInputReader.SlotCount];
    private GamepadState _lastSubmitted;
    private TimeSpan _lastSubmitTime;
    private int _lastPhysicalCount;
    private static readonly TimeSpan RumbleRefresh = TimeSpan.FromMilliseconds(500);
    private readonly HashSet<string> _rumbling = new();
    private (byte Large, byte Small) _rumble;
    private TimeSpan _rumbleSent;
    private volatile string? _lightColor;
    private volatile bool _wantGyro;
    private volatile int _triggerMode; // TriggerMode
    private (byte[]? Left, byte[]? Right) _triggers; // last sent
    private readonly HashSet<string> _triggered = new();
    private TimeSpan _nextTriggers;
    private Guid? _profileId;
    private volatile bool _resetGameTriggers;
    private ProcessWatch? _triggerOwner; // the game that asked for effects
    private TimeSpan _nextOwnerCheck;
    private readonly HashSet<string> _lowBattery = new();
    private string? _lightSent;
    private TimeSpan _nextLight;

    private readonly object _statusGate = new();
    private VirtualPadStatus _padStatus = VirtualPadStatus.NotNeeded;
    private string _padMessage = "";
    private int? _padSlot;
    private PhysicalPadsSnapshot _physical = PhysicalPadsSnapshot.Empty;
    private string[] _padsSignature = Array.Empty<string>();
    private GamepadState _virtual;

    /// <param name="hidingJournalPath">File recording the pads hidden by PadForge, or null to never hide a pad.</param>
    public RemapHost(Func<VirtualPadType, IVirtualPad>? padFactory = null, string? hidingJournalPath = null)
    {
        _padFactory = padFactory ?? ViGEmVirtualPad.Create;
        _hiding = new PadHidingService(hidingJournalPath);
        Engine = new RemapEngine(_injector) { InputChanged = () => _wake.Set() };
    }

    public RemapEngine Engine { get; }

    public VirtualPadStatus PadStatus { get { lock (_statusGate) return _padStatus; } }
    public string PadMessage { get { lock (_statusGate) return _padMessage; } }
    public int? VirtualPadSlot { get { lock (_statusGate) return _padSlot; } }
    public PhysicalPadsSnapshot Physical { get { lock (_statusGate) return _physical; } }
    public GamepadState VirtualOutput { get { lock (_statusGate) return _virtual; } }

    /// <summary>Whether the physical pads are currently hidden from games, and why not when it failed.</summary>
    public (PadHidingStatus Status, string Message) Hiding => _hiding.State;

    /// <summary>Kind of the virtual pad requested by the active profile.</summary>
    public VirtualPadType VirtualPadType => (VirtualPadType)_virtualType;

    /// <summary>How a steering wheel is turned into a controller.</summary>
    public WheelSettings Wheel { set => _sdl.Wheel = value; }

    /// <summary>Why controllers other than XInput cannot be read, or null when SDL works.</summary>
    public string? SdlError => _sdl.Error;

    /// <summary>Raised on the loop thread when physical controllers are plugged or unplugged.</summary>
    public event Action? PhysicalPadsChanged;

    /// <summary>Raised on the loop thread, once per discharge, with the pad whose battery is low.</summary>
    public event Action<PhysicalPad>? BatteryLow;

    public void Start()
    {
        if (_running) return;
        _hooks = new InputHookThread(Engine, _clock);
        _hooks.Start();
        _running = true;
        // a game competes for the processor: stay ahead of it, and keep collector pauses short
        using (var process = Process.GetCurrentProcess()) process.PriorityClass = ProcessPriorityClass.AboveNormal;
        GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;
        _loop = new Thread(Loop) { IsBackground = true, Name = "PadForge engine loop", Priority = ThreadPriority.Highest };
        _loop.Start();
    }

    public void ApplyProfile(Profile? profile)
    {
        Engine.SetProfile(profile);
        if (profile?.Id != _profileId)
        {
            _profileId = profile?.Id;
            _resetGameTriggers = true; // edits keep the game's effects, another profile does not
        }
        _physicalKey = profile?.PhysicalPad;
        _lightColor = profile?.LightColor;
        _wantGyro = profile?.Gyro.Enabled == true;
        _triggerMode = (int)(profile?.Triggers ?? TriggerMode.Off);
        var type = (int)(profile?.VirtualPad ?? VirtualPadType.Xbox360);
        if (type != _virtualType)
        {
            _virtualType = type;
            _replacePad = true; // the loop thread swaps the controller kind
        }
        _wantPad = profile?.UsesVirtualPad == true;
        _hidePads = profile?.Blocking.HidePhysicalPad == true;
        _hideReset = true; // the profile may read another controller
        _nextPadAttempt = TimeSpan.Zero; // retry immediately (e.g. after installing the driver)
    }

    /// <summary>Forces a new attempt to open the virtual pad (after installing ViGEmBus).</summary>
    public void RetryVirtualPad() => _nextPadAttempt = TimeSpan.Zero;

    private void Loop()
    {
        Native.timeBeginPeriod(1);
        if (!_sdl.Initialize()) Trace.WriteLine("PadForge: " + _sdl.Error);
        using var timer = new PrecisionTimer();
        WaitHandle[] waits = { _wake, timer };
        try
        {
            while (_running)
            {
                var now = _clock.Elapsed;
                try
                {
                    Step(now);
                }
                catch (Exception ex)
                {
                    SetStatus(VirtualPadStatus.Error, "Erreur interne : " + ex.Message);
                    DropPad();
                    _nextPadAttempt = now + PadRetryDelay;
                }
                // with no controller at all, nothing needs a millisecond: keys and clicks wake the loop anyway
                var idle = _pad is null && _lastPhysicalCount == 0 && !Engine.HasTimers;
                timer.Start(TimeSpan.FromMilliseconds(idle ? 8 : 1));
                WaitHandle.WaitAny(waits);
            }
        }
        finally
        {
            StopRumble(); // XInput motors would keep running after we exit
            StopTriggers();
            _sdl.Dispose();
            Native.timeEndPeriod(1);
        }
    }

    private void Step(TimeSpan now)
    {
        ManagePadLifecycle(now);

        var reset = _hideReset; // read before the selected controller, which is written first
        if (reset) _hideReset = false;
        var padSlot = _pad?.UserIndex;
        _padsBuffer.Clear();
        _xinput.Poll(now, slot => IsVirtualSlot(slot, padSlot), _padsBuffer);
        _sdl.GyroEnabled = _wantGyro;
        _sdl.Poll(now, _padsBuffer);
        var physical = new PhysicalPadsSnapshot(_padsBuffer.ToArray(), _physicalKey);
        Engine.OnPhysicalPad(physical.Merged);
        float pitch = 0, yaw = 0; // a pad lying still adds nothing
        for (var i = 0; i < physical.Pads.Count; i++)
        {
            var real = physical.Pads[i];
            if (physical.SelectedKey is not null && real.Key != physical.SelectedKey) continue;
            pitch += real.Gyro.Pitch;
            yaw += real.Gyro.Yaw;
        }
        Engine.OnGyro(pitch, yaw);
        UpdateHiding(physical, reset);

        var state = Engine.Tick(now);
        if (_pad is { IsConnected: true } pad
            && (state != _lastSubmitted || now - _lastSubmitTime > TimeSpan.FromMilliseconds(250)))
        {
            pad.Submit(state);
            _lastSubmitted = state;
            _lastSubmitTime = now;
        }

        ForwardRumble(now, physical);
        ApplyLight(now, physical);
        ApplyTriggers(now, physical);
        WatchBatteries(physical);

        lock (_statusGate)
        {
            _physical = physical;
            _virtual = _pad is { IsConnected: true } ? state : GamepadState.Neutral;
            _padSlot = padSlot;
        }

        if (physical.ConnectedCount != _lastPhysicalCount || PadsSignatureChanged(physical))
        {
            _lastPhysicalCount = physical.ConnectedCount;
            PhysicalPadsChanged?.Invoke();
        }
    }

    /// <summary>
    /// Sets the profile's light bar colour, again every two seconds for pads plugged in since (or repainted by
    /// another program). Removing the colour puts the usual blue back once.
    /// </summary>
    private void ApplyLight(TimeSpan now, PhysicalPadsSnapshot physical)
    {
        var wanted = _lightColor;
        if (wanted == _lightSent && (wanted is null || now < _nextLight)) return;
        _nextLight = now + TimeSpan.FromSeconds(2);
        _lightSent = wanted;
        var (r, g, b) = LightColors.Parse(wanted) ?? ((byte)0, (byte)0, (byte)64);
        foreach (var pad in physical.Pads)
        {
            if (pad.Family == PadFamily.PlayStation && (physical.SelectedKey is null || pad.Key == physical.SelectedKey))
                _sdl.SetLight(pad.Key, r, g, b);
        }
    }

    private void WatchBatteries(PhysicalPadsSnapshot physical)
    {
        for (var i = 0; i < physical.Pads.Count; i++)
        {
            var pad = physical.Pads[i];
            if (pad.Battery is not { } battery) continue;
            if (battery.IsLow)
            {
                if (_lowBattery.Add(pad.Key)) BatteryLow?.Invoke(pad);
            }
            else if (battery.Charging || battery.Percent >= 2 * Battery.LowAt)
            {
                _lowBattery.Remove(pad.Key);
            }
        }
    }

    /// <summary>
    /// Adaptive triggers of the DualSense pads read by the profile, sent on change and every two seconds (pads plugged
    /// in since). With nothing to apply they are released once, then left to whoever else drives them.
    /// </summary>
    private void ApplyTriggers(TimeSpan now, PhysicalPadsSnapshot physical)
    {
        var pad = _pad is { IsConnected: true } p ? p : null;
        ForgetGameTriggers(now, pad);
        var wanted = Engine.IsRunning
            ? TriggerEffects.For((TriggerMode)_triggerMode, pad?.Triggers ?? default, pad?.Rumble ?? default)
            : default;
        if (wanted == default)
        {
            StopTriggers();
            return;
        }
        if (Same(wanted.Left, _triggers.Left) && Same(wanted.Right, _triggers.Right) && now < _nextTriggers) return;
        _triggers = wanted;
        _nextTriggers = now + TimeSpan.FromSeconds(2);
        foreach (var real in physical.Pads)
        {
            if (real.Family != PadFamily.PlayStation || (physical.SelectedKey is not null && real.Key != physical.SelectedKey)) continue;
            _triggered.Add(real.Key);
            _sdl.SetTriggers(real.Key, wanted.Left ?? TriggerEffects.Off, wanted.Right ?? TriggerEffects.Off);
        }

        static bool Same(byte[]? a, byte[]? b) => a == b || (a is not null && b is not null && a.AsSpan().SequenceEqual(b));
    }

    /// <summary>Releases the effects a game left behind: another profile, or the game has closed.</summary>
    private void ForgetGameTriggers(TimeSpan now, IVirtualPad? pad)
    {
        var closed = false;
        if (_triggerOwner is not null && now >= _nextOwnerCheck)
        {
            _nextOwnerCheck = now + TimeSpan.FromSeconds(1);
            closed = _triggerOwner.HasExited;
        }
        if (closed || _resetGameTriggers || pad is null)
        {
            _resetGameTriggers = false;
            pad?.ResetTriggers();
            _triggerOwner?.Dispose();
            _triggerOwner = null;
        }
        else if (_triggerOwner is null && pad.Triggers != default)
        {
            _triggerOwner = ProcessWatch.Foreground(); // a game asks for effects while it is in front
        }
    }

    private void StopTriggers()
    {
        foreach (var key in _triggered) _sdl.SetTriggers(key, TriggerEffects.Off, TriggerEffects.Off);
        _triggered.Clear();
        _triggers = default;
    }

    /// <summary>Sends the game's vibration to the physical pads read by the profile.</summary>
    private void ForwardRumble(TimeSpan now, PhysicalPadsSnapshot physical)
    {
        var rumble = _pad is { IsConnected: true } pad && Engine.IsRunning ? pad.Rumble : default;
        if (rumble == default)
        {
            StopRumble();
            return;
        }
        if (rumble == _rumble && now - _rumbleSent < RumbleRefresh) return;
        var keys = physical.Pads.Select(p => p.Key)
            .Where(k => physical.SelectedKey is null || k == physical.SelectedKey).ToHashSet();
        foreach (var key in _rumbling.Where(k => !keys.Contains(k))) Rumble(key, default);
        _rumbling.Clear();
        _rumbling.UnionWith(keys);
        foreach (var key in keys) Rumble(key, rumble);
        _rumble = rumble;
        _rumbleSent = now;
    }

    private void StopRumble()
    {
        foreach (var key in _rumbling) Rumble(key, default);
        _rumbling.Clear();
        _rumble = default;
    }

    private void Rumble(string key, (byte Large, byte Small) value)
    {
        _xinput.Rumble(key, value.Large, value.Small);
        _sdl.Rumble(key, value.Large, value.Small);
    }

    /// <summary>
    /// Hides the pads read by the profile while it runs and its virtual pad is available: suspended or
    /// without the virtual pad, the game must keep the real one. Pads stay hidden while unplugged, so
    /// that a game cannot grab them on reconnection.
    /// </summary>
    private void UpdateHiding(PhysicalPadsSnapshot physical, bool reset)
    {
        var hide = _hidePads && (!_wantPad || _pad is { IsConnected: true }) && !Engine.IsSuspended;
        if (!hide)
        {
            if (!_hidingRequested) return;
            _hidingRequested = false;
            _hideSession.Clear();
            _hiding.Request(Array.Empty<string>());
            return;
        }

        var changed = false;
        if (reset)
        {
            changed = _hideSession.Count > 0;
            _hideSession.Clear();
        }
        for (var i = 0; i < physical.Pads.Count; i++)
        {
            var pad = physical.Pads[i];
            if (pad.InstancePath is { } path && (physical.SelectedKey is null || pad.Key == physical.SelectedKey))
                changed |= _hideSession.Add(path);
        }
        if (!changed) return;
        _hidingRequested = true;
        _hiding.Request(_hideSession.ToArray());
    }

    /// <summary>
    /// Excludes our own virtual pad from the physical pads. Until Windows reports its slot,
    /// any slot that was not a physical pad when we plugged the virtual one is treated as suspect.
    /// </summary>
    private bool IsVirtualSlot(int slot, int? padSlot)
    {
        if (_pad is not { IsConnected: true, UsesXInputSlot: true }) return false;
        if (padSlot is { } s) return s == slot;
        return !_physicalAtPadConnect[slot];
    }

    private bool PadsSignatureChanged(PhysicalPadsSnapshot physical)
    {
        // allocation-free comparison (runs every millisecond)
        var same = physical.Pads.Count == _padsSignature.Length;
        for (var i = 0; same && i < _padsSignature.Length; i++) same = physical.Pads[i].Key == _padsSignature[i];
        if (same) return false;
        _padsSignature = physical.Pads.Select(p => p.Key).ToArray();
        return true;
    }

    private void ManagePadLifecycle(TimeSpan now)
    {
        if (_replacePad)
        {
            _replacePad = false;
            if (_pad is not null) DropPad();
            _nextPadAttempt = TimeSpan.Zero;
        }

        if (!_wantPad)
        {
            if (_pad is not null) DropPad();
            SetStatus(VirtualPadStatus.NotNeeded, "Le profil actif n'utilise pas la manette virtuelle.");
            return;
        }

        if (_pad is { IsConnected: true })
        {
            var slot = _pad.UserIndex;
            var kind = ViGEmVirtualPad.DisplayName(VirtualPadType);
            SetStatus(VirtualPadStatus.Connected, slot is { } s
                ? $"Manette virtuelle {kind} connectée (emplacement XInput {s + 1})."
                : $"Manette virtuelle {kind} connectée.");
            return;
        }

        if (now < _nextPadAttempt) return;
        SetStatus(VirtualPadStatus.Connecting, "Connexion de la manette virtuelle…");
        try
        {
            _pad ??= _padFactory(VirtualPadType);
            _physicalAtPadConnect = Enumerable.Range(0, XInputReader.SlotCount).Select(_xinput.IsConnected).ToArray();
            _pad.Connect();
            _lastSubmitted = GamepadState.Neutral;
        }
        catch (ElevationRequiredException)
        {
            DropPad();
            SetStatus(VirtualPadStatus.ElevationRequired,
                "Cette manette demande les droits administrateur. Au premier usage, son pilote (HIDMaestro) et un certificat créé sur ce PC sont installés.");
            _nextPadAttempt = now + PadRetryDelay;
        }
        catch (VigemBusNotFoundException)
        {
            DropPad();
            SetStatus(VirtualPadStatus.DriverMissing,
                "Pilote ViGEmBus introuvable. Installez-le (voir Paramètres) puis cliquez sur « Réessayer ».");
            _nextPadAttempt = now + PadRetryDelay;
        }
        catch (Exception ex)
        {
            DropPad();
            SetStatus(VirtualPadStatus.Error, "Impossible de créer la manette virtuelle : " + ex.Message);
            _nextPadAttempt = now + PadRetryDelay;
        }
    }

    private void DropPad()
    {
        var pad = _pad;
        _pad = null;
        if (pad is null) return;
        try
        {
            pad.Submit(GamepadState.Neutral);
        }
        catch
        {
            // ignore
        }
        try
        {
            pad.Dispose();
        }
        catch
        {
            // ignore
        }
    }

    private void SetStatus(VirtualPadStatus status, string message)
    {
        lock (_statusGate)
        {
            _padStatus = status;
            _padMessage = message;
        }
    }

    public void Dispose()
    {
        // 1. release every emulated key/button and centre the pad
        Engine.SetProfile(null);
        // 2. stop the loop, then push the neutral report and unplug
        _running = false;
        _loop?.Join(1000);
        DropPad();
        _hiding.Dispose(); // the physical pads become visible again
        // 3. make sure queued key-ups reach Windows before unhooking
        _injector.Flush(TimeSpan.FromMilliseconds(500));
        _hooks?.Dispose();
        _injector.Dispose();
    }
}
