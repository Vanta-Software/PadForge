using System.Runtime.InteropServices;

namespace PadForge.Windows;

/// <summary>Tells when a program has closed, cheaply enough to ask from the engine loop.</summary>
public sealed class ProcessWatch : IDisposable
{
    private const uint Synchronize = 0x00100000;

    private nint _handle;

    private ProcessWatch(nint handle) => _handle = handle;

    /// <summary>Null when the process cannot be watched.</summary>
    public static ProcessWatch? Open(int processId)
    {
        var handle = OpenProcess(Synchronize, false, processId);
        return handle == 0 ? null : new ProcessWatch(handle);
    }

    /// <summary>The program of the window in front, unless it is PadForge itself.</summary>
    public static ProcessWatch? Foreground()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out var id);
        return id == 0 || id == Environment.ProcessId ? null : Open((int)id);
    }

    public bool HasExited => _handle != 0 && WaitForSingleObject(_handle, 0) == 0;

    public void Dispose()
    {
        if (_handle != 0) CloseHandle(_handle);
        _handle = 0;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint OpenProcess(uint access, bool inherit, int processId);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(nint handle, uint milliseconds);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
}
