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

    // Preserve explicit choices, including the old v0.7.4 checkbox.
    internal static VoiceSeparation ResolveSeparation(object? selected, object? legacy) =>
        DecodeSeparation(selected) ?? (legacy is 1 ? VoiceSeparation.Focus : VoiceSeparation.Standard);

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

    // Only explicit changes persist. A saved opt-out skips probing every GPU.
    internal static GpuOptions ReadGpu(bool? enabled = null)
    {
        if (!OperatingSystem.IsWindows()) return new(false, null, []);
        object? stored;
        string? preferred;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            stored = key?.GetValue("UseGpu");
            preferred = key?.GetValue("GpuAdapter") as string;
        }
        catch (Exception) { return new(false, null, []); }
        return ResolveGpu(enabled ?? (stored switch { 0 => false, 1 => true, _ => (bool?)null }),
            preferred, GpuSupport.Scan);
    }

    internal static GpuOptions ResolveGpu(bool? enabled, string? preferred, Func<GpuAdapter[]> scan)
    {
        GpuAdapter[] adapters = enabled == false ? [] : scan();
        return new(enabled ?? (adapters.Length != 0 || preferred != null), preferred, adapters);
    }

    internal static void WriteGpuAdapter(string? id)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        if (id == null) key.DeleteValue("GpuAdapter", false);
        else key.SetValue("GpuAdapter", id, RegistryValueKind.String);
    }

    internal static string? ReadLanguage()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return key?.GetValue("Language") as string;
        }
        catch (Exception) { return null; }
    }

    internal static void WriteLanguage(string code)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        if (code.Length == 0) key.DeleteValue("Language", false);
        else key.SetValue("Language", code, RegistryValueKind.String);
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
