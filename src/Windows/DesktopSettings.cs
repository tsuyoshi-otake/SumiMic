using Microsoft.Win32;
using SumiMic.Core;

namespace SumiMic;

internal static class DesktopSettings
{
    internal const string Key = @"Software\SumiMic";
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal static string StartupCommand => $"\"{Environment.ProcessPath}\" --tray";

    // Portable installs may still have the v0.7.6 selection in HKCU.
    internal static VoiceSeparation? DecodeSeparation(object? stored) => stored switch
    {
        3 => VoiceSeparation.MultiTalker,
        int value when Enum.IsDefined((VoiceSeparation)value) => (VoiceSeparation)value,
        _ => null
    };

    // v0.7.4 wrote the checkbox only on a click. A saved zero was an
    // explicit opt-out, whereas a missing value should use the new default.
    internal static VoiceSeparation ResolveSeparation(object? selected, object? legacy) =>
        DecodeSeparation(selected) ?? (legacy switch
        {
            1 => VoiceSeparation.Focus,
            0 => VoiceSeparation.Standard,
            _ => VoiceSeparation.MultiTalker
        });

    internal static VoiceSeparation ReadSeparation(string keyName = Key)
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(keyName);
                return ResolveSeparation(key?.GetValue("VoiceSeparation"), key?.GetValue("OverlapFocus"));
            }
            catch (Exception) { }
        }
        return ResolveSeparation(null, null);
    }

    internal static void WriteSeparation(VoiceSeparation value)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        key.SetValue("VoiceSeparation", (int)value, RegistryValueKind.DWord);
    }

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
