using PadForge.Core.Engine;
using PadForge.Core.Model;

namespace PadForge.Core.Tests;

public class TriggerTests
{
    [Fact]
    public void ResistanceCoversTheTravelFromItsStart()
    {
        // zones 2 to 9 active, strength 8 (stored as 7) in each
        Assert.Equal(new byte[] { 0x21, 0xFC, 0x03, 0xC0, 0xFF, 0xFF, 0x3F, 0, 0, 0, 0 }, TriggerEffects.Resistance(2, 8));
        Assert.Equal(new byte[] { 0x25, 0x44, 0, 7, 0, 0, 0, 0, 0, 0, 0 }, TriggerEffects.WeaponPull(2, 6, 8));
    }

    [Fact]
    public void AutomaticModeFollowsTheGame()
    {
        var game = (Left: (byte[]?)TriggerEffects.Resistance(0, 1), Right: (byte[]?)null);
        Assert.Same(game.Left, TriggerEffects.For(TriggerMode.Auto, game, (255, 0)).Left); // its own effect first

        var shaking = TriggerEffects.For(TriggerMode.Auto, default, (255, 10));
        Assert.Equal(0x26, shaking.Left![0]);
        Assert.Same(shaking.Left, shaking.Right);

        Assert.Equal(default, TriggerEffects.For(TriggerMode.Auto, default, default)); // nothing to say: hands off
        Assert.Equal(default, TriggerEffects.For(TriggerMode.Off, game, (255, 255)));
        Assert.Equal(0x25, TriggerEffects.For(TriggerMode.Weapon, game, default).Right![0]);
    }

    [Fact]
    public void ProfileKeepsItsTriggerMode() =>
        Assert.Equal(TriggerMode.Heavy, new Profile { Triggers = TriggerMode.Heavy }.Clone().Triggers);
}
