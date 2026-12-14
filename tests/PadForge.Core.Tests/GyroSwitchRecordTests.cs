using PadForge.Core.Engine;
using PadForge.Core.Model;

namespace PadForge.Core.Tests;

public class GyroSwitchRecordTests
{
    private static readonly Binding Ctrl = Binding.OfKey(VirtualKey.LControl), C = Binding.OfKey(VirtualKey.C), E = Binding.OfKey(VirtualKey.E);
    private static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);

    [Fact]
    public void GyroAimsOnlyWhileTheTriggerIsHeld()
    {
        var output = new Mouse();
        var engine = new RemapEngine(output);
        engine.SetProfile(new Profile { Gyro = new() { Enabled = true, Sensitivity = 10 } });
        engine.OnGyro(0, -1); // turning right at 1 rad/s
        engine.Tick(Ms(0));
        engine.Tick(Ms(10));
        Assert.Equal(0, output.X);

        engine.OnPhysicalPad(new GamepadState { LeftTrigger = 255 });
        for (var t = 20; t <= 1010; t += 10) engine.Tick(Ms(t));
        Assert.InRange(output.X, 540, 575); // ~57° at 10 px per degree
        Assert.Equal(0, output.Y);
    }

    [Fact]
    public void BackAndArrowChangeProfileWithoutReachingTheGame()
    {
        var engine = new RemapEngine(new Mouse()) { PadProfileSwitch = true };
        var steps = new List<int>();
        engine.ProfileStepRequested += steps.Add;
        engine.SetProfile(new Profile { PadToPad = new() { Enabled = true } });

        engine.OnPhysicalPad(new GamepadState { Buttons = PadButtons.DPadRight });
        Assert.Empty(steps); // without Back, a normal arrow
        engine.OnPhysicalPad(default);

        var held = new GamepadState { Buttons = PadButtons.Back | PadButtons.DPadLeft };
        engine.OnPhysicalPad(new GamepadState { Buttons = PadButtons.Back });
        engine.OnPhysicalPad(held);
        engine.OnPhysicalPad(held);
        Assert.Equal(new[] { -1 }, steps);
        Assert.Equal(PadButtons.Back, engine.Tick(Ms(0)).Buttons);
    }

    [Fact]
    public void RecordingKeepsCombinationsAndDelays()
    {
        var recorder = new MacroRecorder();
        recorder.Add(Ctrl, true, Ms(0));
        recorder.Add(C, true, Ms(100));
        recorder.Add(C, true, Ms(150)); // repeat
        recorder.Add(C, false, Ms(200));
        recorder.Add(Ctrl, false, Ms(260));
        recorder.Add(E, true, Ms(500));
        recorder.Add(E, false, Ms(580));

        var steps = recorder.Build(Ms(900));
        Assert.Equal(3, steps.Count);
        Assert.True(steps[0].WithNext);
        Assert.Equal((C, 100, false), (steps[1].Output, steps[1].HoldMs, steps[1].WithNext));
        Assert.Equal((E, 80), (steps[2].Output, steps[2].HoldMs));
    }

    [Fact]
    public void RecordingConsumesKeysUntilEscape()
    {
        var engine = new RemapEngine(new Mouse());
        var seen = new List<(Binding, bool)>();
        var stopped = false;
        engine.BeginRecording((b, down) => seen.Add((b, down)), () => stopped = true);
        Assert.True(engine.OnKey(VirtualKey.E, true));
        Assert.True(engine.OnKey(VirtualKey.E, false));
        Assert.True(engine.OnKey(VirtualKey.Escape, true));
        Assert.True(stopped);
        engine.CancelCapture();
        Assert.True(engine.OnKey(VirtualKey.Escape, false)); // its release stays hidden
        Assert.False(engine.OnKey(VirtualKey.E, true));
        Assert.Equal(new[] { (E, true), (E, false) }, seen);
    }

    private sealed class Mouse : IOutputInjector
    {
        public int X, Y;
        public void KeyDown(VirtualKey key) { }
        public void KeyUp(VirtualKey key) { }
        public void MouseDown(MouseButton button) { }
        public void MouseUp(MouseButton button) { }
        public void MouseMove(int dx, int dy) { X += dx; Y += dy; }
    }
}
