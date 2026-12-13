using Microsoft.Win32;

namespace PadForge.Windows;

/// <summary>"Start with Windows" for the current user (HKCU Run key, no administrator rights).</summary>
public sealed class StartupRegistration
{
    /// <summary>Starts PadForge in the notification area, without its window.</summary>
    public const string BackgroundArgument = "--background";

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private readonly string _valueName;
    private readonly string _command;

    public StartupRegistration(string valueName, string executablePath)
    {
        _valueName = valueName;
        _command = $"\"{executablePath}\" {BackgroundArgument}";
    }

    public bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return string.Equals(key?.GetValue(_valueName) as string, _command, StringComparison.OrdinalIgnoreCase);
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue(_valueName, _command);
            else key.DeleteValue(_valueName, throwOnMissingValue: false);
        }
    }
}
