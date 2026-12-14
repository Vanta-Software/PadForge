using PadForge.Core.Model;

namespace PadForge.Core.Engine;

/// <summary>
/// Effects of the DualSense adaptive triggers, as the 11-byte blocks of its output report
/// (modes 0x05 off, 0x21 resistance, 0x25 weapon, 0x26 vibration).
/// </summary>
public static class TriggerEffects
{
    public const int Length = 11;

    public static readonly byte[] Off = { 0x05, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
    private static readonly byte[] Light = Resistance(start: 2, strength: 3);
    private static readonly byte[] Heavy = Resistance(start: 2, strength: 8);
    private static readonly byte[] Weapon = WeaponPull(start: 2, end: 6, strength: 8);
    // built once: the engine asks every millisecond
    private static readonly byte[][] Low = Enumerable.Range(1, 8).Select(a => Vibration(a, 30)).ToArray();
    private static readonly byte[][] High = Enumerable.Range(1, 8).Select(a => Vibration(a, 80)).ToArray();

    /// <summary>
    /// What the triggers of the real pad should do, or null to leave them alone. In automatic mode the game's own
    /// effects win (virtual DualSense); otherwise the triggers follow the vibration the game asks for.
    /// </summary>
    public static (byte[]? Left, byte[]? Right) For(TriggerMode mode, (byte[]? Left, byte[]? Right) game,
        (byte Large, byte Small) rumble)
    {
        switch (mode)
        {
            case TriggerMode.Light: return (Light, Light);
            case TriggerMode.Heavy: return (Heavy, Heavy);
            case TriggerMode.Weapon: return (Weapon, Weapon);
            case TriggerMode.Auto:
                if (game.Left is not null || game.Right is not null) return game;
                var strongest = Math.Max(rumble.Large, rumble.Small);
                if (strongest == 0) return default;
                var block = (rumble.Large >= rumble.Small ? Low : High)[strongest * 7 / 255];
                return (block, block);
            default: return default;
        }
    }

    /// <summary>Constant resistance from a position (0-9) to the end of the travel, strength 1-8.</summary>
    public static byte[] Resistance(int start, int strength) => Zones(0x21, start, strength);

    /// <summary>A hard point between two positions that gives way, like a gun trigger.</summary>
    public static byte[] WeaponPull(int start, int end, int strength)
    {
        var zones = 1 << start | 1 << end;
        return new byte[] { 0x25, (byte)zones, (byte)(zones >> 8), (byte)(strength - 1), 0, 0, 0, 0, 0, 0, 0 };
    }

    /// <summary>Vibration of the trigger once pressed a little, amplitude 1-8, frequency in hertz.</summary>
    public static byte[] Vibration(int amplitude, byte hertz)
    {
        var block = Zones(0x26, 1, amplitude);
        block[9] = hertz;
        return block;
    }

    // ten zones along the travel: a bit per active zone, then three bits of strength per zone
    private static byte[] Zones(byte mode, int start, int strength)
    {
        int active = 0;
        uint force = 0;
        for (var i = start; i < 10; i++)
        {
            active |= 1 << i;
            force |= (uint)(strength - 1) << (3 * i);
        }
        return new byte[]
        {
            mode, (byte)active, (byte)(active >> 8),
            (byte)force, (byte)(force >> 8), (byte)(force >> 16), (byte)(force >> 24), 0, 0, 0, 0,
        };
    }
}
