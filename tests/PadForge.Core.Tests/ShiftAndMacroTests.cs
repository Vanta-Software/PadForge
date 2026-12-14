using PadForge.Core.Engine;
using PadForge.Core.Model;
using PadForge.Core.Storage;

namespace PadForge.Core.Tests;

public class ShiftAndMacroTests
{
    private static readonly TimeSpan T0 = TimeSpan.FromSeconds(10);
    private static Binding K(VirtualKey k) => Binding.OfKey(k);
    private static Binding P(PadControl c) => Binding.OfPad(c);
    private static GamepadState Pad(PadButtons b) => new() { Buttons = b };

    private static (RemapEngine, RecordingInjector) Create(Profile profile)
    {
        var output = new RecordingInjector();
        var engine = new RemapEngine(output);
        engine.SetProfile(profile);
        return (engine, output);
    }

    private static Profile ShiftProfile() => new()
    {
        Shift = P(PadControl.LeftShoulder),
        Mappings =
        {
            new Mapping(P(PadControl.A), K(VirtualKey.E)),
            new Mapping(P(PadControl.A), K(VirtualKey.R)) { Shifted = true },
            new Mapping(P(PadControl.B), K(VirtualKey.F)),
        },
    };

    [Fact]
    public void ShiftSwitchesLayerAndUnlistedInputsKeepTheirMapping()
    {
        var (engine, output) = Create(ShiftProfile());
        engine.OnPhysicalPad(Pad(PadButtons.LeftShoulder));
        engine.OnPhysicalPad(Pad(PadButtons.LeftShoulder | PadButtons.A | PadButtons.B));
        Assert.Equal(new[] { "+R", "+F" }, output.Events);
    }

    [Fact]
    public void ReleasingShiftFirstStillReleasesWhatWasPressed()
    {
        var (engine, output) = Create(ShiftProfile());
        engine.OnPhysicalPad(Pad(PadButtons.LeftShoulder));
        engine.OnPhysicalPad(Pad(PadButtons.LeftShoulder | PadButtons.A));
        engine.OnPhysicalPad(Pad(PadButtons.A));
        engine.OnPhysicalPad(GamepadState.Neutral);
        Assert.Equal(new[] { "+R", "-R" }, output.Events);
    }

    [Fact]
    public void ShiftOnlyMappingKeepsPassthroughUntilShiftIsHeld()
    {
        var (engine, _) = Create(new Profile
        {
            PadToPad = new PadToPadSettings { Enabled = true },
            Shift = P(PadControl.LeftShoulder),
            Mappings = { new Mapping(P(PadControl.A), P(PadControl.Y)) { Shifted = true } },
        });

        engine.OnPhysicalPad(Pad(PadButtons.A));
        Assert.Equal(PadButtons.A, engine.Tick(T0).Buttons);
        engine.OnPhysicalPad(GamepadState.Neutral);

        engine.OnPhysicalPad(Pad(PadButtons.LeftShoulder)); // the Shift button itself is never copied
        Assert.Equal(PadButtons.None, engine.Tick(T0).Buttons);
        engine.OnPhysicalPad(Pad(PadButtons.LeftShoulder | PadButtons.A));
        Assert.Equal(PadButtons.Y, engine.Tick(T0).Buttons);
    }

    [Fact]
    public void KeyRepeatDoesNotHideTheReleaseOfAKeyAppsSawDown()
    {
        var (engine, _) = Create(new Profile
        {
            Shift = K(VirtualKey.Q),
            Blocking = new BlockingSettings { BlockMappedKeys = true },
            Mappings = { new Mapping(K(VirtualKey.A), K(VirtualKey.R)) { Shifted = true } },
        });
        Assert.False(engine.OnKey(VirtualKey.A, true));
        engine.OnKey(VirtualKey.Q, true);
        Assert.False(engine.OnKey(VirtualKey.A, true)); // auto-repeat
        Assert.False(engine.OnKey(VirtualKey.A, false));
    }

    private static Profile CtrlCThenE() => new()
    {
        Mappings =
        {
            new Mapping(P(PadControl.A), K(VirtualKey.E))
            {
                Macro = new()
                {
                    new MacroStep { Output = K(VirtualKey.LControl), WithNext = true },
                    new MacroStep { Output = K(VirtualKey.C), HoldMs = 30, PauseMs = 20 },
                    new MacroStep { Output = K(VirtualKey.E), HoldMs = 30 },
                },
            },
        },
    };

    private static void Run(RemapEngine engine, int fromMs, int toMs)
    {
        for (var t = fromMs; t <= toMs; t++) engine.Tick(T0 + TimeSpan.FromMilliseconds(t));
    }

    [Fact]
    public void MacroPlaysItsStepsOnceEvenIfTheButtonIsReleased()
    {
        var (engine, output) = Create(CtrlCThenE());
        engine.OnPhysicalPad(Pad(PadButtons.A));
        engine.OnPhysicalPad(GamepadState.Neutral);
        Run(engine, 0, 500);
        Assert.Equal(new[] { "+LControl", "+C", "-C", "-LControl", "+E", "-E" }, output.Events);
    }

    [Fact]
    public void SuspendingStopsAMacroAndReleasesItsKeys()
    {
        var (engine, output) = Create(CtrlCThenE());
        engine.OnPhysicalPad(Pad(PadButtons.A));
        Run(engine, 0, 5);
        engine.SetSuspended(true);
        Run(engine, 6, 500);
        Assert.Empty(output.KeysHeld);
        Assert.DoesNotContain("+E", output.Events);
    }

    [Fact]
    public void TurboRepeatsWhileHeldAndEndsReleased()
    {
        var (engine, output) = Create(new Profile
        {
            Mappings = { new Mapping(P(PadControl.A), K(VirtualKey.E)) { TurboHz = 10 } },
        });
        engine.OnPhysicalPad(Pad(PadButtons.A));
        Run(engine, 0, 500);
        Assert.InRange(output.Events.Count(e => e == "+E"), 5, 6); // 10 presses per second for half a second

        engine.OnPhysicalPad(GamepadState.Neutral);
        Run(engine, 501, 800);
        Assert.Empty(output.KeysHeld);
        Assert.Equal(output.Events.Count(e => e == "+E"), output.Events.Count(e => e == "-E"));
    }

    [Fact]
    public void ShiftAndMacroSurviveSaveAndLoad()
    {
        var profile = CtrlCThenE();
        profile.Shift = P(PadControl.LeftShoulder);
        profile.Mappings[0].Shifted = true;
        profile.Mappings[0].Macro![0] = profile.Mappings[0].Macro![0] with { HoldMs = 999999 };

        var loaded = PadForgeJson.DeserializeProfile(PadForgeJson.SerializeProfile(profile));

        Assert.Equal(profile.Shift, loaded.Shift);
        Assert.True(loaded.Mappings[0].Shifted);
        Assert.Equal(3, loaded.Mappings[0].Macro!.Count);
        Assert.Equal(MacroStep.MaxMs, loaded.Mappings[0].Macro![0].HoldMs);
    }
}
