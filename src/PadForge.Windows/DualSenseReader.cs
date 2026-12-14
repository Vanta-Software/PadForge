using PadForge.Core.Model;

namespace PadForge.Windows;

/// <summary>Asks a DualSense for its body colour. Takes up to a few hundred milliseconds: never call it on the engine loop.</summary>
internal static class DualSenseReader
{
    public static string? ReadColorCode(string hidPath)
    {
        try
        {
            var device = SdlNative.SDL_hid_open_path(hidPath);
            if (device == IntPtr.Zero) return null;
            try
            {
                // USB takes the plain request; Bluetooth ignores it and needs the CRC
                return Ask(device, bluetooth: false) ?? Ask(device, bluetooth: true);
            }
            finally
            {
                SdlNative.SDL_hid_close(device);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    private static string? Ask(IntPtr device, bool bluetooth)
    {
        var request = DualSense.SerialRequest(bluetooth);
        if (SdlNative.SDL_hid_send_feature_report(device, request, (nuint)request.Length) < 0) return null;
        var reply = new byte[DualSense.ReportLength];
        for (var attempt = 0; attempt < 10; attempt++)
        {
            Thread.Sleep(20);
            reply[0] = 0x81;
            if (SdlNative.SDL_hid_get_feature_report(device, reply, (nuint)reply.Length) < 0) return null;
            if (DualSense.ColorCode(reply) is { } code) return code;
        }
        return null;
    }
}
