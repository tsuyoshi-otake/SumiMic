using System.Diagnostics;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using SumiMic.Core;

namespace SumiMic;

internal static partial class UsbAudio
{
    internal const string Id = "sumimic:local";
    internal const string Installer = "USBip-0.9.8.1-x64.exe";
    internal const string Release = "https://github.com/vadimgrn/usbip-win2/releases/tag/v.0.9.8.1";
    private const string InstallerHash = "38cad6d4432b52d5bb9409d9ad03b72fdffc4ada4cd3a48fbeca1a2752a8518a";
    private static readonly string Client = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.ProgramFiles), "USBip", "usbip.exe");

    internal static bool Installed => OperatingSystem.IsWindows() && File.Exists(Client);

    // Only an explicit click in the setup dialog can launch the upstream
    // interactive installer. The normal application never requests elevation.
    internal static async Task LaunchInstaller()
    {
        string file = Path.Combine(AppContext.BaseDirectory, "driver", Installer);
        using var stream = File.OpenRead(file);
        byte[] hash = await SHA256.HashDataAsync(stream);
        if (!Convert.ToHexString(hash).Equals(InstallerHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("セットアップの内容が公式版と一致しません。配布元を確認してください。");
        using var p = Process.Start(new ProcessStartInfo(file) { UseShellExecute = true, Verb = "runas" })
            ?? throw new IOException("セットアップを開けませんでした。");
        await p.WaitForExitAsync();
        if (p.ExitCode != 0) throw new IOException("セットアップが完了しませんでした。");
    }

    internal static bool IsMic(string? name) => name?.Contains("SumiMic", StringComparison.OrdinalIgnoreCase) == true;
    // The Windows USB audio driver can supply a generic localized friendly
    // name. Match our complete PnP instance including serial in that case.
    // The private test VID/PID alone is deliberately insufficient.
    private static readonly string UsbInstance =
        $@"USB\VID_{UsbMicrophone.Vid:X4}&PID_{UsbMicrophone.Pid:X4}\{UsbMicrophone.Serial}";
    internal static bool IsInstance(ReadOnlySpan<char> id) => id.Equals(UsbInstance, StringComparison.OrdinalIgnoreCase);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint Locate(out uint node, string instance, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Parent")]
    private static partial uint Parent(out uint parent, uint node, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_IDW")]
    private static unsafe partial uint DeviceId(uint node, char* buffer, uint chars, uint flags);

    private static unsafe bool HasMicParent(string endpoint)
    {
        if (!OperatingSystem.IsWindows() || Locate(out uint node, @"SWD\MMDEVAPI\" + endpoint, 0) != 0)
            return false;
        const int capacity = 200; // MAX_DEVICE_ID_LEN
        char* id = stackalloc char[capacity];
        for (int depth = 0; depth < 4; ++depth)
        {
            if (Parent(out uint parent, node, 0) != 0 || DeviceId(parent, id, capacity, 0) != 0) break;
            if (IsInstance(MemoryMarshal.CreateReadOnlySpanFromNullTerminated(id))) return true;
            node = parent;
        }
        return false;
    }

    internal static bool IsMic(MMDevice device) =>
        IsMic(device.FriendlyName) || IsMic(device.DeviceFriendlyName) || HasMicParent(device.ID);

    internal static string? Find(MMDeviceEnumerator manager)
    {
        string? found = null;
        foreach (var d in manager.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            using (d) if (IsMic(d)) found = d.FriendlyName;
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
        if (!Installed) throw new InvalidOperationException("接続手順から USBip を標準の場所にインストールしてください。");
        if (Find(manager) != null) throw new InvalidOperationException("SumiMic マイクがすでにあります。別の送信を止めてから再試行してください。");
        stop.ThrowIfCancellationRequested();
        report(new("接続中", "SumiMic 仮想マイクを Windows に接続しています。"));
        using var attach = Process.Start(Command(server)) ?? throw new IOException("USBip を起動できませんでした。");
        long start = Environment.TickCount64;
        try
        {
            while (!attach.WaitForExit(75))
            {
                stop.ThrowIfCancellationRequested();
                if (Environment.TickCount64 - start > 15000) throw new TimeoutException("USBip の接続がタイムアウトしました。");
            }
            stop.ThrowIfCancellationRequested();
            if (attach.ExitCode != 0)
                throw new IOException("USBip の接続に失敗しました。ドライバーの導入状況と再起動の要否を確認してください。");
            while (Environment.TickCount64 - start < 25000)
            {
                stop.ThrowIfCancellationRequested();
                if (server.Error != null) throw new IOException("仮想マイクの接続が切れました。USBip の状態を確認してください。");
                if (server.Connected && Find(manager) is string name) return name;
                stop.WaitHandle.WaitOne(150);
            }
            throw new TimeoutException("Windows に SumiMic マイクが見つかりません。録音デバイスと USBip を確認してください。");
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
