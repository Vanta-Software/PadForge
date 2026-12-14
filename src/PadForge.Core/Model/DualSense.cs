namespace PadForge.Core.Model;

/// <summary>Body colours of a DualSense edition (approximate tints used by the on-screen drawing, 0xRRGGBB).</summary>
public sealed record DualSenseEdition(string Name, int Shell, int Center = 0x141416);

/// <summary>
/// Reading a DualSense's factory serial number: feature report 0x80 asks, 0x81 answers, and characters
/// 5-6 of the serial are the body colour. Read-only: no other factory command must ever be sent here.
/// Protocol and colour codes as used by dualshock-tools and dualsense-ts.
/// </summary>
public static class DualSense
{
    public const int ReportLength = 64;

    private static readonly Dictionary<string, DualSenseEdition> Editions = new()
    {
        ["00"] = new("Blanc", 0xE8E8EC), ["01"] = new("Midnight Black", 0x26272E, 0x101013),
        ["02"] = new("Cosmic Red", 0xB5122E), ["03"] = new("Nova Pink", 0xE2468B),
        ["04"] = new("Galactic Purple", 0x6B3F8F), ["05"] = new("Starlight Blue", 0x58BCE4),
        ["06"] = new("Grey Camouflage", 0x7E8184), ["07"] = new("Volcanic Red", 0x8E2A24),
        ["08"] = new("Sterling Silver", 0xA9ADB3), ["09"] = new("Cobalt Blue", 0x1E3F8F),
        ["10"] = new("Chroma Teal", 0x1F8A8A), ["11"] = new("Chroma Indigo", 0x3B3A86),
        ["12"] = new("Chroma Pearl", 0xD9D3E3), ["13"] = new("HyperPop Techno Red", 0xC4202F),
        ["14"] = new("HyperPop Remix Green", 0x4BAA50), ["15"] = new("HyperPop Rhythm Blue", 0x2C5FD0),
        ["30"] = new("30e anniversaire", 0x9A9A9E, 0x55565C),
        ["Z1"] = new("God of War Ragnarök", 0xC9D6E0), ["Z2"] = new("Spider-Man 2", 0xA3161E),
        ["Z3"] = new("Astro Bot", 0xE8E8EC), ["Z4"] = new("Fortnite", 0x3B5BC8),
        ["Z5"] = new("Monster Hunter Wilds", 0xB8AE9C), ["Z6"] = new("The Last of Us", 0x4A4A46),
        ["Z7"] = new("Ghost of Yōtei Gold", 0xB8923A), ["Z8"] = new("Ghost of Yōtei Black", 0x1F1D1A),
        ["ZA"] = new("God of War 20e anniversaire", 0x7A1F1F), ["ZB"] = new("Icon Blue", 0x1B4FD1),
        ["ZC"] = new("Astro Bot Joyful", 0xEDEDF2), ["ZD"] = new("Marathon", 0xB4DC34),
        ["ZE"] = new("Genshin Impact", 0xE9E2D0), ["ZF"] = new("007 First Light", 0x1C1C1F),
        ["ZH"] = new("GTA VI Black", 0x17171A), ["ZI"] = new("GTA VI White", 0xE8E8EC),
        ["ZJ"] = new("Wolverine Battle Yellow", 0xE5B423), ["ZK"] = new("Wolverine Adamantium", 0x9FA4AA),
        ["ZM"] = new("Gran Turismo", 0x70757D),
    };

    /// <summary>The edition with this colour code, or null when unknown.</summary>
    public static DualSenseEdition? Edition(string? code) => code is not null && Editions.TryGetValue(code, out var e) ? e : null;

    /// <summary>The "read serial number" request. Bluetooth additionally requires a trailing CRC.</summary>
    public static byte[] SerialRequest(bool bluetooth)
    {
        var report = new byte[ReportLength];
        report[0] = 0x80;
        report[1] = 0x01; // system
        report[2] = 0x13; // read serial number
        if (bluetooth)
        {
            var crc = Crc32(report.AsSpan(0, ReportLength - 4), Crc32(new byte[] { 0x53 })); // 0x53 = HID "set feature"
            BitConverter.TryWriteBytes(report.AsSpan(ReportLength - 4), crc);
        }
        return report;
    }

    /// <summary>Colour code from a 0x81 report, or null when it is not a complete answer to the request.</summary>
    public static string? ColorCode(ReadOnlySpan<byte> reply)
    {
        // report id, system, read serial, status 2 (complete), then the serial in ASCII
        if (reply.Length < 10 || reply[0] != 0x81 || reply[1] != 0x01 || reply[2] != 0x13 || reply[3] != 0x02) return null;
        var (a, b) = ((char)reply[8], (char)reply[9]);
        return char.IsAsciiLetterOrDigit(a) && char.IsAsciiLetterOrDigit(b) ? new string(new[] { a, b }) : null;
    }

    /// <summary>Standard CRC-32 (zlib); pass the previous result to continue.</summary>
    public static uint Crc32(ReadOnlySpan<byte> data, uint previous = 0)
    {
        var crc = ~previous;
        foreach (var b in data)
        {
            crc ^= b;
            for (var i = 0; i < 8; i++) crc = (crc >> 1) ^ (0xEDB88320u & (uint)-(int)(crc & 1));
        }
        return ~crc;
    }
}
