using Microsoft.Win32;

namespace PadTuner.App;

/// <summary>
/// Start with Windows via the per-user Run key (no admin rights needed). PadTuner is started
/// with <see cref="Argument"/> and then goes straight to the tray.
/// </summary>
public static class Autostart
{
    public const string Argument = "--autostart";

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "PadTuner";
    private const string OldValueName = "PadPilot"; // the app's name before 2.0

    private static string Command => $"\"{Environment.ProcessPath}\" {Argument}";

    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string;
        }
    }

    public static void Enable()
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        key.SetValue(ValueName, Command);
    }

    public static void Disable()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        key?.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    /// <summary>
    /// If PadTuner.exe was moved, point the existing autostart entry at the new location. An entry of
    /// PadPilot is replaced, so that Windows doesn't start both.
    /// </summary>
    public static void RefreshPath()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (key?.GetValue(OldValueName) is string)
        {
            key.SetValue(ValueName, Command);
            key.DeleteValue(OldValueName, throwOnMissingValue: false);
        }
        if (key?.GetValue(ValueName) is string current && current != Command)
            key.SetValue(ValueName, Command);
    }
}
