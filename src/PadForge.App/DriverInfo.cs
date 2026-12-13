using System.IO;
using Microsoft.Win32;

namespace PadForge.App;

public static class DriverInfo
{
    public const string BundledSetupName = "ViGEmBus_1.22.0_x64_x86_arm64.exe";
    public const string OfficialReleaseUrl = "https://github.com/nefarius/ViGEmBus/releases/tag/v1.22.0";

    /// <summary>The driver registers a kernel service named "ViGEmBus".</summary>
    public static bool IsViGEmBusInstalled()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\ViGEmBus");
            return key is not null;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Optional driver that hides the physical pad from games.</summary>
    public const string HidHideSetupName = "HidHide_1.5.230_x64.exe";
    public const string HidHideReleaseUrl = "https://github.com/nefarius/HidHide/releases/tag/v1.5.230.0";

    /// <summary>Path of an official signed installer shipped next to PadForge.exe, if present.</summary>
    public static string? BundledSetupPath(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "redist", name);
        return File.Exists(path) ? path : null;
    }
}
