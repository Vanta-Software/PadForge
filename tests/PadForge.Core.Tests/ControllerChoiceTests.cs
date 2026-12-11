using PadForge.Core.Model;
using PadForge.Core.Storage;
using Xunit;

namespace PadForge.Core.Tests;

public class ControllerChoiceTests
{
    [Fact]
    public void Profile_round_trips_virtual_pad_kind_and_physical_pad()
    {
        var p = new Profile { Name = "ds4", VirtualPad = VirtualPadType.DualShock4, PhysicalPad = "sdl:054c0ce6:0", PhysicalPadName = "DualSense" };
        var json = PadForgeJson.SerializeProfile(p);
        Assert.Contains("\"dualShock4\"", json, StringComparison.OrdinalIgnoreCase);

        var back = PadForgeJson.DeserializeProfile(json);
        Assert.Equal(VirtualPadType.DualShock4, back.VirtualPad);
        Assert.Equal("sdl:054c0ce6:0", back.PhysicalPad);
        Assert.Equal("DualSense", back.PhysicalPadName);
    }

    [Fact]
    public void Older_profiles_default_to_xbox_360_and_every_controller()
    {
        var back = PadForgeJson.DeserializeProfile("""{ "schemaVersion": 1, "id": "6f0c7c51-2a8e-4d1b-9a77-0d6c1a1f0009", "name": "old", "mappings": [] }""");
        Assert.Equal(VirtualPadType.Xbox360, back.VirtualPad);
        Assert.Null(back.PhysicalPad);
    }

    [Fact]
    public void Clone_keeps_controller_choice()
    {
        var p = new Profile { VirtualPad = VirtualPadType.DualShock4, PhysicalPad = "xinput:1", PhysicalPadName = "Pad" };
        var c = p.Clone(newIdentity: true);
        Assert.Equal(VirtualPadType.DualShock4, c.VirtualPad);
        Assert.Equal("xinput:1", c.PhysicalPad);
        Assert.Equal("Pad", c.PhysicalPadName);
    }

    [Theory]
    [InlineData(PadFamily.Xbox, PadControl.A, "Bouton A")]
    [InlineData(PadFamily.PlayStation, PadControl.A, "Croix ✕")]
    [InlineData(PadFamily.PlayStation, PadControl.Y, "Triangle △")]
    [InlineData(PadFamily.PlayStation, PadControl.RightTrigger, "Gâchette R2")]
    [InlineData(PadFamily.Nintendo, PadControl.A, "Bouton B (bas)")]
    [InlineData(PadFamily.Generic, PadControl.B, "Bouton B")]
    public void Labels_follow_the_controller_family(PadFamily family, PadControl control, string expected) =>
        Assert.Equal(expected, PadControlInfo.DisplayName(control, family));

    [Fact]
    public void Virtual_pad_kind_gives_the_label_family()
    {
        Assert.Equal(PadFamily.Xbox, PadControlInfo.FamilyOf(VirtualPadType.Xbox360));
        Assert.Equal(PadFamily.PlayStation, PadControlInfo.FamilyOf(VirtualPadType.DualShock4));
    }
}
