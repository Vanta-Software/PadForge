using PadForge.Core.Engine;
using PadForge.Core.Model;
using PadForge.Core.Storage;

namespace PadForge.Core.Tests;

internal sealed class RecordingInjector : IOutputInjector
{
    public List<string> Events { get; } = new();
    public HashSet<VirtualKey> KeysHeld { get; } = new();
    public HashSet<MouseButton> MouseHeld { get; } = new();

    public void KeyDown(VirtualKey key) { Events.Add($"+{key}"); KeysHeld.Add(key); }
    public void KeyUp(VirtualKey key) { Events.Add($"-{key}"); KeysHeld.Remove(key); }
    public void MouseDown(MouseButton b) { Events.Add($"+M{b}"); MouseHeld.Add(b); }
    public void MouseUp(MouseButton b) { Events.Add($"-M{b}"); MouseHeld.Remove(b); }
    public int MovedX, MovedY, MoveCalls;
    public void MouseMove(int dx, int dy) { MovedX += dx; MovedY += dy; MoveCalls++; }
}

public class RemapEngineTests
{
    private static readonly TimeSpan T0 = TimeSpan.FromSeconds(10);

    private static (RemapEngine Engine, RecordingInjector Out) Create(Profile profile)
    {
        var output = new RecordingInjector();
        var engine = new RemapEngine(output);
        engine.SetProfile(profile);
        return (engine, output);
    }

    private static Profile Zqsd() => DefaultProfiles.All().Single(p => p.Id == DefaultProfiles.ZqsdId);

    [Fact]
    public void PadButtonPressesAndReleasesKeyE()
    {
        var (engine, output) = Create(DefaultProfiles.PadToKeyboard());

        engine.OnPhysicalPad(new GamepadState { Buttons = PadButtons.A });
        Assert.Equal(new[] { "+E" }, output.Events);

        engine.OnPhysicalPad(new GamepadState { Buttons = PadButtons.A }); // held: no repeat
        Assert.Single(output.Events);

        engine.OnPhysicalPad(GamepadState.Neutral);
        Assert.Equal(new[] { "+E", "-E" }, output.Events);
    }

    private static Profile PadMouse(StickSide side = StickSide.Right) => new()
    {
        PadMouse = new PadMouseSettings { Enabled = true, Stick = side, Speed = 1000, Deadzone = 0.15, Curve = 1 },
    };

    private static void Run(RemapEngine engine, int ms)
    {
        for (var t = 0; t <= ms; t++) engine.Tick(T0 + TimeSpan.FromMilliseconds(t));
    }

    [Fact]
    public void StickMovesCursorAtConfiguredSpeed()
    {
        var (engine, output) = Create(PadMouse());
        engine.OnPhysicalPad(new GamepadState { RightX = 32767 });
        Run(engine, 1000);
        Assert.InRange(output.MovedX, 960, 1010); // ~1000 px in one second at full deflection
        Assert.Equal(0, output.MovedY);
        Assert.InRange(output.MoveCalls, 900, 1001); // at most one per millisecond, like a gaming mouse
    }

    [Fact]
    public void StickUpMovesCursorUpAndLeftStickCanBeChosen()
    {
        var (engine, output) = Create(PadMouse(StickSide.Left));
        engine.OnPhysicalPad(new GamepadState { LeftY = 32767, RightX = 32767 });
        Run(engine, 200);
        Assert.True(output.MovedY < -150);
        Assert.Equal(0, output.MovedX); // the right stick is ignored
    }

    [Fact]
    public void StickInsideDeadzoneOrSuspendedDoesNotMoveCursor()
    {
        var (engine, output) = Create(PadMouse());
        engine.OnPhysicalPad(new GamepadState { RightX = 3000 });
        Run(engine, 300);
        Assert.Equal(0, output.MoveCalls);

        engine.OnPhysicalPad(new GamepadState { RightX = 32767 });
        engine.SetSuspended(true);
        Run(engine, 300);
        Assert.Equal(0, output.MoveCalls);
    }

    [Fact]
    public void PadMouseSettingsSurviveJsonAndClone()
    {
        var p = PadMouse(StickSide.Left);
        p.PadMouse.InvertY = true;
        var back = PadForgeJson.DeserializeProfile(PadForgeJson.SerializeProfile(p)).Clone();
        Assert.True(back.PadMouse.Enabled);
        Assert.Equal(StickSide.Left, back.PadMouse.Stick);
        Assert.True(back.PadMouse.InvertY);
        Assert.False(back.UsesVirtualPad);
    }

    private static Profile PadToPad(params Mapping[] mappings)
    {
        var p = new Profile { PadToPad = new PadToPadSettings { Enabled = true } };
        p.Mappings.AddRange(mappings);
        return p;
    }

    [Fact]
    public void PadToPadCopiesButtonsSticksAndTriggersAnalog()
    {
        var (engine, _) = Create(PadToPad());
        engine.OnPhysicalPad(new GamepadState(PadButtons.A | PadButtons.DPadLeft, 40, 200, 12000, -8000, -32768, 32767));
        var v = engine.Tick(T0);
        Assert.Equal(PadButtons.A | PadButtons.DPadLeft, v.Buttons);
        Assert.Equal((40, 200), (v.LeftTrigger, v.RightTrigger));
        Assert.Equal((12000, -8000), (v.LeftX, v.LeftY));
        Assert.Equal((-32767, 32767), (v.RightX, v.RightY));
        Assert.True(PadToPad().UsesVirtualPad);
    }

    [Fact]
    public void PadToPadRemappedControlsFollowTheirMappingOnly()
    {
        var (engine, output) = Create(PadToPad(
            new Mapping(Binding.OfPad(PadControl.A), Binding.OfPad(PadControl.B)),
            new Mapping(Binding.OfPad(PadControl.LeftStickUp), Binding.OfPad(PadControl.DPadUp)),
            new Mapping(Binding.OfPad(PadControl.X), Binding.OfKey(VirtualKey.E))));

        engine.OnPhysicalPad(new GamepadState(PadButtons.A | PadButtons.X | PadButtons.Y, 0, 0, 5000, 30000, 0, 0));
        var v = engine.Tick(T0);
        Assert.Equal(PadButtons.B | PadButtons.Y | PadButtons.DPadUp, v.Buttons); // A → B, X → key only, Y copied
        Assert.Equal((0, 0), (v.LeftX, v.LeftY)); // left stick has a remapped direction: no longer copied
        Assert.Equal(new[] { "+E" }, output.Events);

        engine.OnPhysicalPad(GamepadState.Neutral);
        Assert.True(engine.Tick(T0).IsNeutral);
    }

    [Fact]
    public void PadToPadStopsWhenSuspendedOrDisabled()
    {
        var (engine, _) = Create(PadToPad());
        engine.OnPhysicalPad(new GamepadState(PadButtons.A, 255, 0, 32767, 0, 0, 0));
        engine.SetSuspended(true);
        Assert.True(engine.Tick(T0).IsNeutral);

        var (plain, _) = Create(new Profile());
        plain.OnPhysicalPad(new GamepadState(PadButtons.A, 255, 0, 32767, 0, 0, 0));
        Assert.True(plain.Tick(T0).IsNeutral);
    }

    [Fact]
    public void PadTriggerPastThresholdClicksMouse()
    {
        var (engine, output) = Create(DefaultProfiles.PadToKeyboard());
        engine.OnPhysicalPad(new GamepadState { RightTrigger = 100 });
        Assert.Empty(output.Events);
        engine.OnPhysicalPad(new GamepadState { RightTrigger = 200 });
        Assert.Equal(new[] { "+MLeft" }, output.Events);
        engine.OnPhysicalPad(GamepadState.Neutral);
        Assert.Equal(new[] { "+MLeft", "-MLeft" }, output.Events);
    }

    [Fact]
    public void PadDisconnectionReleasesHeldKeys()
    {
        var (engine, output) = Create(DefaultProfiles.PadToKeyboard());
        engine.OnPhysicalPad(new GamepadState { Buttons = PadButtons.A | PadButtons.B });
        Assert.Equal(2, output.KeysHeld.Count);
        engine.OnPhysicalPad(GamepadState.Neutral); // what the host sends on disconnect
        Assert.Empty(output.KeysHeld);
    }

    [Fact]
    public void ZqsdDrivesLeftStick()
    {
        var (engine, _) = Create(Zqsd());

        engine.OnKey(VirtualKey.Z, true);
        var s = engine.Tick(T0);
        Assert.Equal(32767, s.LeftY);
        Assert.Equal(0, s.LeftX);

        engine.OnKey(VirtualKey.D, true);
        s = engine.Tick(T0);
        Assert.Equal(RemapEngine.ToAxis(Math.Sqrt(0.5)), s.LeftX);
        Assert.Equal(RemapEngine.ToAxis(Math.Sqrt(0.5)), s.LeftY);

        engine.OnKey(VirtualKey.Q, true); // left + right cancel out
        s = engine.Tick(T0);
        Assert.Equal(0, s.LeftX);
        Assert.Equal(32767, s.LeftY);

        engine.OnKey(VirtualKey.Z, false);
        engine.OnKey(VirtualKey.Q, false);
        engine.OnKey(VirtualKey.D, false);
        Assert.True(engine.Tick(T0).IsNeutral);
    }

    [Fact]
    public void KeyRepeatDoesNotDoubleCount()
    {
        var (engine, _) = Create(Zqsd());
        engine.OnKey(VirtualKey.Z, true);
        engine.OnKey(VirtualKey.Z, true);
        engine.OnKey(VirtualKey.Z, true);
        engine.OnKey(VirtualKey.Z, false);
        Assert.True(engine.Tick(T0).IsNeutral);
    }

    [Fact]
    public void MouseClickPullsRightTrigger()
    {
        var (engine, _) = Create(Zqsd());
        engine.OnMouseButton(MouseButton.Left, true);
        Assert.Equal(255, engine.Tick(T0).RightTrigger);
        engine.OnMouseButton(MouseButton.Left, false);
        Assert.Equal(0, engine.Tick(T0).RightTrigger);
    }

    [Fact]
    public void MouseMotionDeflectsRightStickThenReturnsToNeutral()
    {
        var (engine, _) = Create(Zqsd());
        var t = T0;
        engine.Tick(t);

        for (var i = 0; i < 10; i++)
        {
            t += TimeSpan.FromMilliseconds(4);
            engine.OnMouseMove(20, 0, t); // 5 counts/ms to the right
            engine.Tick(t);
        }
        var moving = engine.Tick(t);
        Assert.True(moving.RightX > 10000, $"RightX={moving.RightX}");
        Assert.Equal(0, moving.LeftX);

        t += TimeSpan.FromMilliseconds(100); // mouse stopped
        Assert.True(engine.Tick(t).IsNeutral);
    }

    [Fact]
    public void MouseMovingDownPushesStickDown()
    {
        var (engine, _) = Create(Zqsd());
        var t = T0;
        engine.Tick(t);
        t += TimeSpan.FromMilliseconds(4);
        engine.OnMouseMove(0, 20, t);
        Assert.True(engine.Tick(t).RightY < 0);
    }

    [Fact]
    public void SuspendReleasesEverythingAndIgnoresInput()
    {
        var profile = Zqsd();
        profile.Mappings.Add(new(Binding.OfKey(VirtualKey.K), Binding.OfKey(VirtualKey.L)));
        var (engine, output) = Create(profile);

        engine.OnKey(VirtualKey.Z, true);
        engine.OnKey(VirtualKey.K, true);
        engine.OnMouseButton(MouseButton.Left, true);
        Assert.False(engine.Tick(T0).IsNeutral);
        Assert.Contains(VirtualKey.L, output.KeysHeld);

        engine.SetSuspended(true);
        Assert.True(engine.Tick(T0).IsNeutral);
        Assert.Empty(output.KeysHeld);

        engine.OnKey(VirtualKey.S, true);
        Assert.True(engine.Tick(T0).IsNeutral);

        // releasing keys pressed before the suspension must not emit anything odd
        engine.OnKey(VirtualKey.K, false);
        Assert.Equal(new[] { "+L", "-L" }, output.Events);
    }

    [Fact]
    public void HotkeyTogglesSuspensionAndIsSwallowed()
    {
        var (engine, _) = Create(Zqsd());
        engine.SetHotkey(new Hotkey(VirtualKey.F8, Ctrl: true, Alt: true));
        var changes = new List<bool>();
        engine.SuspendedChanged += changes.Add;

        engine.OnKey(VirtualKey.Z, true);
        Assert.False(engine.OnKey(VirtualKey.LControl, true));
        engine.OnKey(VirtualKey.LAlt, true);
        Assert.True(engine.OnKey(VirtualKey.F8, true));
        Assert.True(engine.OnKey(VirtualKey.F8, true));   // auto-repeat: still swallowed, no toggle
        Assert.True(engine.OnKey(VirtualKey.F8, false));
        Assert.True(engine.IsSuspended);
        Assert.True(engine.Tick(T0).IsNeutral);

        Assert.True(engine.OnKey(VirtualKey.F8, true));
        engine.OnKey(VirtualKey.F8, false);
        Assert.False(engine.IsSuspended);
        Assert.Equal(new[] { true, false }, changes);
    }

    [Fact]
    public void HotkeyRequiresExactModifiers()
    {
        var (engine, _) = Create(Zqsd());
        engine.SetHotkey(new Hotkey(VirtualKey.F8, Ctrl: true, Alt: true));
        Assert.False(engine.OnKey(VirtualKey.F8, true));
        engine.OnKey(VirtualKey.F8, false);
        Assert.False(engine.IsSuspended);
    }

    [Fact]
    public void ChangingProfileReleasesEmulatedInputs()
    {
        var (engine, output) = Create(DefaultProfiles.PadToKeyboard());
        engine.OnPhysicalPad(new GamepadState { Buttons = PadButtons.A });
        Assert.Contains(VirtualKey.E, output.KeysHeld);

        engine.SetProfile(Zqsd());
        Assert.Empty(output.KeysHeld);

        engine.OnKey(VirtualKey.Z, true);
        engine.SetProfile(null);
        Assert.True(engine.Tick(T0).IsNeutral);
    }

    [Fact]
    public void BlockingFollowsProfileSettings()
    {
        var profile = Zqsd();
        var (engine, _) = Create(profile);
        Assert.False(engine.OnKey(VirtualKey.Z, true));
        Assert.False(engine.OnKey(VirtualKey.Z, false));

        profile.Blocking.BlockMappedKeys = true;
        profile.Blocking.BlockMappedMouseButtons = true;
        engine.SetProfile(profile);

        Assert.True(engine.OnKey(VirtualKey.Z, true));
        Assert.True(engine.OnKey(VirtualKey.Z, false));
        Assert.False(engine.OnKey(VirtualKey.P, true));   // unmapped keys always pass
        Assert.True(engine.OnMouseButton(MouseButton.Left, true));
        Assert.True(engine.OnMouseButton(MouseButton.Left, false));
        Assert.False(engine.OnMouseButton(MouseButton.Middle, true));
    }

    [Fact]
    public void BlockedKeyUpIsAlsoBlockedAfterSuspension()
    {
        var profile = Zqsd();
        profile.Blocking.BlockMappedKeys = true;
        var (engine, _) = Create(profile);
        Assert.True(engine.OnKey(VirtualKey.Z, true));
        engine.SetSuspended(true);
        Assert.True(engine.OnKey(VirtualKey.Z, false)); // the app never saw the down
        Assert.False(engine.OnKey(VirtualKey.Z, true)); // suspended: passes through
    }

    [Fact]
    public void MouseMovementBlockedOnlyWhenRequested()
    {
        var profile = Zqsd();
        var (engine, _) = Create(profile);
        Assert.False(engine.OnMouseMove(5, 5, T0));
        profile.Blocking.BlockMouseMovement = true;
        engine.SetProfile(profile);
        Assert.True(engine.OnMouseMove(5, 5, T0));
        engine.SetSuspended(true);
        Assert.False(engine.OnMouseMove(5, 5, T0));
    }

    [Fact]
    public void TwoSourcesOnSameTargetReleaseOnlyWhenBothUp()
    {
        var profile = new Profile
        {
            Mappings =
            {
                new(Binding.OfKey(VirtualKey.J), Binding.OfPad(PadControl.A)),
                new(Binding.OfKey(VirtualKey.K), Binding.OfPad(PadControl.A)),
            },
        };
        var (engine, _) = Create(profile);
        engine.OnKey(VirtualKey.J, true);
        engine.OnKey(VirtualKey.K, true);
        engine.OnKey(VirtualKey.J, false);
        Assert.Equal(PadButtons.A, engine.Tick(T0).Buttons);
        engine.OnKey(VirtualKey.K, false);
        Assert.Equal(PadButtons.None, engine.Tick(T0).Buttons);
    }

    [Fact]
    public void CaptureConsumesNextInput()
    {
        var (engine, _) = Create(Zqsd());
        Binding? captured = null;
        engine.BeginCapture(b => captured = b);
        Assert.True(engine.OnKey(VirtualKey.Z, true));
        Assert.Equal(Binding.OfKey(VirtualKey.Z), captured);
        Assert.True(engine.Tick(T0).IsNeutral);
        Assert.True(engine.OnKey(VirtualKey.Z, false));

        engine.BeginCapture(b => captured = b);
        engine.OnPhysicalPad(new GamepadState { Buttons = PadButtons.Y });
        Assert.Equal(Binding.OfPad(PadControl.Y), captured);
    }
}
