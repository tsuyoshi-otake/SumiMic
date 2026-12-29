using Microsoft.Win32;

namespace SumiMic;

internal static class DesktopSettings
{
    internal const string Key = @"Software\SumiMic";
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal static string StartupCommand => $"\"{Environment.ProcessPath}\" --tray";

    internal static bool Read(string name, bool fallback = false)
    {
        if (!OperatingSystem.IsWindows()) return fallback;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(name == "Startup" ? Run : Key);
            if (name == "Startup")
                return string.Equals(key?.GetValue("SumiMic") as string, StartupCommand, StringComparison.OrdinalIgnoreCase);
            return key?.GetValue(name) is int value ? value == 1 : fallback;
        }
        catch (Exception) { return fallback; }
    }

    internal static void Write(string name, bool on)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var key = Registry.CurrentUser.CreateSubKey(name == "Startup" ? Run : Key);
        if (name != "Startup") key.SetValue(name, on ? 1 : 0, RegistryValueKind.DWord);
        else if (on) key.SetValue("SumiMic", StartupCommand, RegistryValueKind.String);
        else key.DeleteValue("SumiMic", false);
    }
}
