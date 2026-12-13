using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using PadForge.Core.Hiding;

namespace PadForge.Windows;

/// <summary>
/// Control device of the HidHide filter driver (Nefarius Software Solutions, MIT licence). Any user
/// may configure it: administrator rights are only needed to install the driver.
/// Only one program can hold it open, so it is opened for each change and closed right away.
/// </summary>
public sealed class HidHideDevice : IHidHideDevice
{
    private const uint GENERIC_READ = 0x80000000;
    private const uint ShareAll = 0x7;
    private const uint OPEN_EXISTING = 3;
    private const int ERROR_FILE_NOT_FOUND = 2;
    private const int ERROR_ACCESS_DENIED = 5;

    // CTL_CODE(32769, function, METHOD_BUFFERED, FILE_READ_DATA)
    private static uint Code(uint function) => (32769u << 16) | (1u << 14) | (function << 2);
    private static readonly uint GetAllowed = Code(2048), SetAllowed = Code(2049);
    private static readonly uint GetHidden = Code(2050), SetHidden = Code(2051);
    private static readonly uint GetActive = Code(2052), SetActive = Code(2053);
    private static readonly uint GetInverse = Code(2054);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[]? input, int inputSize, byte[]? output, int outputSize,
        out int returned, IntPtr overlapped);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint QueryDosDeviceW(string device, char[] target, int max);

    private readonly SafeFileHandle _handle;

    private HidHideDevice(SafeFileHandle handle) => _handle = handle;

    /// <summary>The driver package registers a kernel service named "HidHide".</summary>
    public static bool IsInstalled()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\HidHide");
            return key is not null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static IHidHideDevice Open()
    {
        var handle = CreateFileW(@"\\.\HidHide", GENERIC_READ, ShareAll, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (!handle.IsInvalid) return new HidHideDevice(handle);
        var error = Marshal.GetLastWin32Error();
        handle.Dispose();
        throw new PadHidingException(error switch
        {
            ERROR_FILE_NOT_FOUND => IsInstalled()
                ? "HidHide est installé mais pas encore actif : redémarrez le PC."
                : "Le pilote HidHide n'est pas installé.",
            ERROR_ACCESS_DENIED => "HidHide est utilisé par un autre programme : fermez sa fenêtre de configuration.",
            _ => "HidHide ne répond pas : " + new Win32Exception(error).Message,
        });
    }

    public List<string> HiddenDevices { get => ReadList(GetHidden); set => WriteList(SetHidden, value); }

    public List<string> AllowedApplications { get => ReadList(GetAllowed); set => WriteList(SetAllowed, value); }

    public bool Active { get => ReadFlag(GetActive); set => Control(SetActive, new[] { (byte)(value ? 1 : 0) }, null); }

    public bool Inverse => ReadFlag(GetInverse);

    private bool ReadFlag(uint code)
    {
        var buffer = new byte[1];
        Control(code, null, buffer);
        return buffer[0] != 0;
    }

    private List<string> ReadList(uint code)
    {
        var size = Control(code, null, null); // the driver answers with the size it needs, in bytes
        if (size == 0) return new();
        var buffer = new byte[size];
        size = Control(code, null, buffer);
        return ParseMultiString(Encoding.Unicode.GetString(buffer, 0, Math.Min(size, buffer.Length)));
    }

    private void WriteList(uint code, List<string> values) => Control(code, Encoding.Unicode.GetBytes(ToMultiString(values)), null);

    internal static List<string> ParseMultiString(string text) =>
        text.Split('\0', StringSplitOptions.RemoveEmptyEntries).ToList();

    /// <summary>"a\0b\0\0"; an empty list is a lone pair of terminators.</summary>
    internal static string ToMultiString(IReadOnlyCollection<string> values) =>
        values.Count == 0 ? "\0\0" : string.Concat(values.Select(v => v + "\0")) + "\0";

    private int Control(uint code, byte[]? input, byte[]? output)
    {
        if (!DeviceIoControl(_handle, code, input, input?.Length ?? 0, output, output?.Length ?? 0, out var returned, IntPtr.Zero))
            throw new PadHidingException("HidHide a refusé la commande : " + new Win32Exception(Marshal.GetLastWin32Error()).Message);
        return returned;
    }

    /// <summary>"C:\Program Files\x.exe" → "\Device\HarddiskVolume3\Program Files\x.exe", the form HidHide compares.</summary>
    public static string? ToNativePath(string path)
    {
        var full = Path.GetFullPath(path);
        if (full.Length < 3 || full[1] != ':') return null; // network path
        var buffer = new char[1024];
        var length = QueryDosDeviceW(full[..2], buffer, buffer.Length);
        if (length == 0) return null;
        var target = new string(buffer, 0, Array.IndexOf(buffer, '\0'));
        if (target.StartsWith(@"\??\", StringComparison.Ordinal)) return ToNativePath(target[4..] + full[2..]); // SUBST drive
        return target + full[2..];
    }

    public void Dispose() => _handle.Dispose();
}
