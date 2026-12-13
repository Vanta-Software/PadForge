using System.Runtime.InteropServices;
using System.Text;

namespace PadForge.Windows;

/// <summary>
/// Plug and Play helpers. Used to recognise the controllers created by ViGEmBus (ours or another
/// tool's), so that PadForge never reads its own virtual pad back as a physical one.
/// </summary>
internal static class DeviceTree
{
    private const int CR_SUCCESS = 0;
    private const uint CM_DRP_SERVICE = 0x00000005;
    private const uint CM_LOCATE_DEVNODE_NORMAL = 0;

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_Parent(out uint parent, uint devInst, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_DevNode_Registry_PropertyW(uint devInst, uint property, out uint regType,
        byte[]? buffer, ref uint length, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_IDW(uint devInst, StringBuilder buffer, int length, uint flags);

    /// <summary>Device instance path of an interface path as Windows spells it, or null when it is not a Plug and Play device.</summary>
    public static string? CanonicalInstanceId(string? interfacePath)
    {
        if (ToInstanceId(interfacePath) is not { } id) return null;
        if (CM_Locate_DevNodeW(out var node, id, CM_LOCATE_DEVNODE_NORMAL) != CR_SUCCESS) return null;
        var buffer = new StringBuilder(256); // MAX_DEVICE_ID_LEN = 200
        return CM_Get_Device_IDW(node, buffer, buffer.Capacity, 0) == CR_SUCCESS ? buffer.ToString() : null;
    }

    /// <summary>
    /// True when the device behind an interface path (e.g. <c>\\?\HID#VID_054C&amp;PID_05C4#…#{guid}</c>)
    /// hangs below the ViGEmBus driver.
    /// </summary>
    public static bool IsViGEmDevice(string? interfacePath)
    {
        var instanceId = ToInstanceId(interfacePath);
        if (instanceId is null) return false;
        try
        {
            if (CM_Locate_DevNodeW(out var node, instanceId, CM_LOCATE_DEVNODE_NORMAL) != CR_SUCCESS) return false;
            for (var depth = 0; depth < 6; depth++)
            {
                if (string.Equals(ServiceOf(node), "ViGEmBus", StringComparison.OrdinalIgnoreCase)) return true;
                if (CM_Get_Parent(out var parent, node, 0) != CR_SUCCESS) return false;
                node = parent;
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
        }
        return false;
    }

    /// <summary>"\\?\HID#VID_x&amp;PID_y#7&amp;abc&amp;0&amp;0000#{guid}" → "HID\VID_x&amp;PID_y\7&amp;abc&amp;0&amp;0000".</summary>
    internal static string? ToInstanceId(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        var p = path;
        if (p.StartsWith(@"\\?\", StringComparison.Ordinal) || p.StartsWith(@"\\.\", StringComparison.Ordinal)) p = p[4..];
        else return null; // not an interface path (e.g. "XInput#0")
        var guid = p.LastIndexOf("#{", StringComparison.Ordinal);
        if (guid > 0) p = p[..guid];
        return p.Replace('#', '\\');
    }

    private static string? ServiceOf(uint node)
    {
        uint length = 0;
        CM_Get_DevNode_Registry_PropertyW(node, CM_DRP_SERVICE, out _, null, ref length, 0);
        if (length == 0) return null;
        var buffer = new byte[length];
        if (CM_Get_DevNode_Registry_PropertyW(node, CM_DRP_SERVICE, out _, buffer, ref length, 0) != CR_SUCCESS) return null;
        return Encoding.Unicode.GetString(buffer, 0, (int)length).TrimEnd('\0');
    }
}
