using System.Diagnostics;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using SumiMic.Core;

namespace SumiMic;

internal static partial class UsbAudio
{
    internal const string Id = "sumimic:local";
    private static readonly string Client = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.ProgramFiles), "USBip", "usbip.exe");

    internal static bool Installed => OperatingSystem.IsWindows() && File.Exists(Client);

    internal static bool IsMic(string? name) => name?.Contains("SumiMic", StringComparison.OrdinalIgnoreCase) == true;
    // The interactive installer writes the current user's selection only.
    // Missing or malformed configuration never activates a virtual device.
    private const string Settings = @"Software\SumiMic";
    internal static UsbIdentity? ReadIdentity()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Settings);
            return UsbIdentity.Parse(key?.GetValue("UsbId", null,
                RegistryValueOptions.DoNotExpandEnvironmentNames) as string);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return null;
        }
    }

    internal static void SaveIdentity(UsbIdentity? identity)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        using var key = Registry.CurrentUser.CreateSubKey(Settings);
        if (identity == null) key.DeleteValue("UsbId", false);
        else key.SetValue("UsbId", identity.ToString(), RegistryValueKind.String);
    }

    internal static Device Route(bool installed, UsbIdentity? identity)
    {
        string label = !installed ? Tr("UsbFirst") : identity == null ? Tr("UsbUnset") : "USBip";
        return new(Id, Tr("VirtualDevice", label), !installed || identity == null);
    }

    // Localized endpoint names may be generic. Match both words and the serial.
    internal static bool IsInstance(ReadOnlySpan<char> id, UsbIdentity identity) =>
        id.Equals(identity.Instance, StringComparison.OrdinalIgnoreCase);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint Locate(out uint node, string instance, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Parent")]
    private static partial uint Parent(out uint parent, uint node, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_IDW")]
    private static unsafe partial uint DeviceId(uint node, char* buffer, uint chars, uint flags);

    private static unsafe bool HasMicParent(string endpoint, UsbIdentity identity)
    {
        if (!OperatingSystem.IsWindows() || Locate(out uint node, @"SWD\MMDEVAPI\" + endpoint, 0) != 0)
            return false;
        const int capacity = 200; // MAX_DEVICE_ID_LEN
        char* id = stackalloc char[capacity];
        for (int depth = 0; depth < 4; ++depth)
        {
            if (Parent(out uint parent, node, 0) != 0 || DeviceId(parent, id, capacity, 0) != 0) break;
            if (IsInstance(MemoryMarshal.CreateReadOnlySpanFromNullTerminated(id), identity)) return true;
            node = parent;
        }
        return false;
    }

    internal static bool IsMic(MMDevice device, UsbIdentity? identity) =>
        IsMic(device.FriendlyName) || IsMic(device.DeviceFriendlyName) ||
        (identity != null && HasMicParent(device.ID, identity));

    internal static string? Find(MMDeviceEnumerator manager, UsbIdentity identity)
    {
        string? found = null;
        foreach (var d in manager.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            using (d) if (IsMic(d, identity)) found = d.FriendlyName;
        return found;
    }

    internal static ProcessStartInfo Command(LocalMic server)
    {
        var start = new ProcessStartInfo(Client) { UseShellExecute = false, CreateNoWindow = true };
        foreach (string arg in new[] { "--tcp-port", server.Port.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "attach", "-r", "127.0.0.1", "-b", server.BusId, "--once", "--terse" })
            start.ArgumentList.Add(arg);
        return start;
    }

    internal static string Attach(LocalMic server, MMDeviceEnumerator manager, Action<Update> report, CancellationToken stop)
    {
        if (!Installed) throw new InvalidOperationException(Tr("InstallUsb"));
        if (Find(manager, server.Identity) != null) throw new InvalidOperationException(Tr("MicExists"));
        stop.ThrowIfCancellationRequested();
        report(new(Tr("Connecting"), Tr("ConnectingWindows")));
        using var attach = Process.Start(Command(server)) ?? throw new IOException(Tr("StartUsbFailed"));
        long start = Environment.TickCount64;
        try
        {
            while (!attach.WaitForExit(75))
            {
                stop.ThrowIfCancellationRequested();
                if (Environment.TickCount64 - start > 15000) throw new TimeoutException(Tr("UsbTimeout"));
            }
            stop.ThrowIfCancellationRequested();
            if (attach.ExitCode != 0)
                throw new IOException(Tr("ConnectFailed"));
            while (Environment.TickCount64 - start < 25000)
            {
                stop.ThrowIfCancellationRequested();
                if (server.Error != null) throw new IOException(Tr("UsbLost"));
                if (server.Connected && Find(manager, server.Identity) is string name) return name;
                stop.WaitHandle.WaitOne(150);
            }
            throw new TimeoutException(Tr("NoSumiMic"));
        }
        finally
        {
            if (!attach.HasExited)
            {
                try { attach.Kill(); } catch (InvalidOperationException) { }
            }
        }
    }
}
