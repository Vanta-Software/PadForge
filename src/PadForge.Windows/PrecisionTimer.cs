using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PadForge.Windows;

/// <summary>
/// One-shot high-resolution timer (Windows 10 1803+). Unlike a wait with a timeout, it stays precise
/// when Windows ignores the 1 ms timer request of a minimized or covered window.
/// </summary>
internal sealed class PrecisionTimer : WaitHandle
{
    private const uint HighResolution = 0x2;
    private const uint AllAccess = 0x1F0003;

    public PrecisionTimer()
    {
        var handle = CreateWaitableTimerExW(0, 0, HighResolution, AllAccess);
        if (handle == 0) throw new Win32Exception();
        SafeWaitHandle = new SafeWaitHandle(handle, ownsHandle: true);
    }

    public void Start(TimeSpan delay)
    {
        var due = -delay.Ticks; // negative: relative, in 100 ns units
        if (!SetWaitableTimer(SafeWaitHandle, in due, 0, 0, 0, false)) throw new Win32Exception();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint CreateWaitableTimerExW(nint attributes, nint name, uint flags, uint access);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetWaitableTimer(SafeWaitHandle timer, in long due, int period, nint routine, nint argument, bool resume);
}
