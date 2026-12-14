using PadForge.Core.Engine;
using PadForge.Core.Model;

namespace PadForge.Core.Tests;

public class DeadzoneTests
{
    [Fact]
    public void SmallDeflectionsAreIgnoredAndTheRestIsStretched()
    {
        Assert.Equal((0, 0), RemapEngine.Deadzone(3000, -2000, 0.2)); // drift
        Assert.Equal((32767, 0), RemapEngine.Deadzone(32767, 0, 0.2)); // full stays full
        var (x, y) = RemapEngine.Deadzone(19660, 0, 0.2); // 60 % → half of what is left
        Assert.InRange(x, 16300, 16450);
        Assert.Equal(0, y);
        Assert.Equal((100, -100), RemapEngine.Deadzone(100, -100, 0)); // off: untouched
        Assert.Equal((-32768, -32768), RemapEngine.Deadzone(-32768, -32768, 0.2)); // corners do not overflow
    }

    [Fact]
    public void EachStickHasItsOwnDeadzone()
    {
        var engine = new RemapEngine(new Silent());
        engine.SetProfile(new Profile { PadToPad = new() { Enabled = true }, LeftDeadzone = 0.3 });
        engine.OnPhysicalPad(new GamepadState { LeftX = 6000, RightX = 6000 });
        var state = engine.Tick(TimeSpan.Zero);
        Assert.Equal(0, state.LeftX);
        Assert.InRange(state.RightX, 5990, 6010);
    }

    [Fact]
    public void BatteryIsLowOnlyWhenDraining()
    {
        Assert.True(new Battery(20).IsLow);
        Assert.False(new Battery(5, Charging: true).IsLow);
        Assert.False(new Battery(60, Exact: false).IsLow);
        Assert.Equal("batterie moyenne", new Battery(60, Exact: false).Text);
        Assert.Equal("batterie 45 % (en charge)", new Battery(45, Charging: true).Text);
    }

    private sealed class Silent : IOutputInjector
    {
        public void KeyDown(VirtualKey key) { }
        public void KeyUp(VirtualKey key) { }
        public void MouseDown(MouseButton button) { }
        public void MouseUp(MouseButton button) { }
        public void MouseMove(int dx, int dy) { }
    }
}
