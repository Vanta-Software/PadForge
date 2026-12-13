using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PadForge.Windows;

/// <summary>A program that currently shows a window.</summary>
public sealed record RunningProgram(string Title, string Executable);

/// <summary>
/// Lists running processes by file name. Uses a system snapshot: no process is opened, so it also
/// works for games protected by an anti-cheat and needs no administrator rights.
/// </summary>
public static class RunningPrograms
{
    private const uint TH32CS_SNAPPROCESS = 0x00000002;
    private static readonly IntPtr InvalidHandle = new(-1);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PROCESSENTRY32W
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32FirstW(IntPtr snapshot, ref PROCESSENTRY32W entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32NextW(IntPtr snapshot, ref PROCESSENTRY32W entry);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    /// <summary>File names of every running process ("GTA5.exe"), case-insensitive.</summary>
    public static HashSet<string> ExecutableNames() => new(Snapshot().Values, StringComparer.OrdinalIgnoreCase);

    private static Dictionary<int, string> Snapshot()
    {
        var snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snapshot == InvalidHandle) throw new Win32Exception();
        try
        {
            var names = new Dictionary<int, string>();
            var entry = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
            for (var ok = Process32FirstW(snapshot, ref entry); ok; ok = Process32NextW(snapshot, ref entry))
                names[(int)entry.th32ProcessID] = entry.szExeFile;
            return names;
        }
        finally
        {
            CloseHandle(snapshot);
        }
    }

    /// <summary>Programs with a visible window, sorted by title, without PadForge itself.</summary>
    public static List<RunningProgram> WithWindow()
    {
        var names = Snapshot();
        var result = new List<RunningProgram>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id == Environment.ProcessId || process.MainWindowHandle == IntPtr.Zero) continue;
                    var title = process.MainWindowTitle.Trim();
                    if (title.Length == 0 || !names.TryGetValue(process.Id, out var exe)) continue;
                    if (result.All(r => !r.Executable.Equals(exe, StringComparison.OrdinalIgnoreCase)))
                        result.Add(new RunningProgram(title, exe));
                }
                catch (InvalidOperationException)
                {
                    // the process has just exited
                }
            }
        }
        return result.OrderBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
