using System.Text;
using PadForge.Core.Model;
using PadForge.Core.Storage;

namespace PadForge.Core.Tests;

public class ColorTests
{
    private static byte[] Reply(string serial)
    {
        var reply = new byte[64];
        new byte[] { 0x81, 0x01, 0x13, 0x02 }.CopyTo(reply, 0);
        Encoding.ASCII.GetBytes(serial).CopyTo(reply, 4);
        return reply;
    }

    [Fact]
    public void ColorCodeIsCharactersFiveAndSixOfTheSerial()
    {
        Assert.Equal("05", DualSense.ColorCode(Reply("A12305XXX00000000")));
        Assert.Equal("Starlight Blue", DualSense.Edition("05")!.Name);
        Assert.Null(DualSense.ColorCode(new byte[64]));        // no answer yet
        Assert.Null(DualSense.ColorCode(Reply("")));           // serial never written
        Assert.Null(DualSense.Edition("??"));
    }

    [Fact]
    public void BluetoothRequestCarriesAStandardCrc()
    {
        Assert.Equal(0xCBF43926u, DualSense.Crc32(Encoding.ASCII.GetBytes("123456789"))); // reference check value
        var usb = DualSense.SerialRequest(false);
        var bt = DualSense.SerialRequest(true);
        Assert.Equal(new byte[] { 0x80, 0x01, 0x13 }, usb.Take(3));
        Assert.All(usb.Skip(3), b => Assert.Equal(0, b));
        var signed = new byte[] { 0x53 }.Concat(bt.Take(60)).ToArray();
        Assert.Equal(DualSense.Crc32(signed), BitConverter.ToUInt32(bt, 60));
    }

    [Theory]
    [InlineData("#FF0090", "#FF0090")]
    [InlineData("rouge", null)]
    public void OnlyValidLightColorsAreLoaded(string saved, string? loaded)
    {
        var profile = PadForgeJson.DeserializeProfile(PadForgeJson.SerializeProfile(new Profile { LightColor = saved }));
        Assert.Equal(loaded, profile.LightColor);
    }
}
