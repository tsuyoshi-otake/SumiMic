using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace SumiMic;

// The app, the per-user installer and the microphone setup use the same
// return codes. Only the original, hash-pinned vendor installer is elevated.
internal static class DriverSetup
{
    internal const string Argument = "--install-microphone";
    internal const string Installer = "USBip-0.9.8.1-x64.exe";
    internal const string Release = "https://github.com/vadimgrn/usbip-win2/releases/tag/v.0.9.8.1";
    private const string InstallerHash = "38cad6d4432b52d5bb9409d9ad03b72fdffc4ada4cd3a48fbeca1a2752a8518a";
    private const string Registration =
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{199505b0-b93d-4521-a8c7-897818e0205a}_is1";
    internal enum Result { Ready = 0, BadFile = 13, Cancelled = 1223, Failed = 1603, Existing = 1638, Restart = 3010 }
    internal enum State { Missing, Installed, Registered }

    [SupportedOSPlatform("windows")]
    private static bool Registered(RegistryHive hive, RegistryView view)
    {
        using var root = RegistryKey.OpenBaseKey(hive, view);
        using var entry = root.OpenSubKey(Registration);
        return entry != null;
    }

    // The vendor's PrepareToInstall uninstalls older versions. Do not invoke
    // it over an existing installation, including a non-standard location.
    private static State Detect()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        if (UsbAudio.Installed) return State.Installed;
        return Registered(RegistryHive.LocalMachine, RegistryView.Registry64)
            || Registered(RegistryHive.LocalMachine, RegistryView.Registry32)
            || Registered(RegistryHive.CurrentUser, RegistryView.Default)
            ? State.Registered : State.Missing;
    }

    internal static Task<Result> Install() => Run(Path.Combine(AppContext.BaseDirectory, "driver", Installer),
        Detect, async info =>
        {
            using var p = Process.Start(info) ?? throw new IOException("USBip");
            await p.WaitForExitAsync().ConfigureAwait(false);
            return p.ExitCode;
        });

    internal static async Task<Result> Run(string path, Func<State> detect, Func<ProcessStartInfo, Task<int>> launch)
    {
        try
        {
            switch (detect())
            {
                case State.Installed: return Result.Ready;
                case State.Registered: return Result.Existing;
            }
            // Keep the file open read-only through UAC and installation.
            using var stream = File.OpenRead(path);
            byte[] hash = await SHA256.HashDataAsync(stream).ConfigureAwait(false);
            if (!Convert.ToHexString(hash).Equals(InstallerHash, StringComparison.OrdinalIgnoreCase))
                return Result.BadFile;

            var info = new ProcessStartInfo(path) { UseShellExecute = true, Verb = "runas",
                WorkingDirectory = Path.GetDirectoryName(path)! };
            // Inno Setup keeps the progress window visible. Never initiate a
            // reboot or automatically close another application's processes.
            foreach (string arg in new[] { "/SP-", "/SILENT", "/NORESTART", "/RESTARTEXITCODE=3010",
                "/NOCLOSEAPPLICATIONS", "/NORESTARTAPPLICATIONS", "/NOICONS",
                "/COMPONENTS=main,client", "/TASKS=vcredist" })
                info.ArgumentList.Add(arg);

            int code = await launch(info).ConfigureAwait(false);
            if (code is 2 or 5 or 1223) return Result.Cancelled;
            if (code is not (0 or 3010)) return Result.Failed;
            if (detect() != State.Installed) return Result.Failed;
            return code == 3010 ? Result.Restart : Result.Ready;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return Result.Cancelled; }
        catch (FileNotFoundException) { return Result.BadFile; }
        catch (DirectoryNotFoundException) { return Result.BadFile; }
        catch (Exception) { return Result.Failed; }
    }

    internal static string Message(Result result) => result switch
    {
        Result.Ready => "USBip を確認しました。USB ID を保存して画面を閉じると、無音のマイクを接続します。",
        Result.Restart => "USBip を導入しました。作業を保存して Windows を再起動してください。",
        Result.Cancelled => "仮想マイクの追加をキャンセルしました。試聴はそのまま使えます。",
        Result.Existing => "既存の USBip を検出したため変更していません。標準の場所にクライアントがあるか確認してください。",
        Result.BadFile => "付属の USBip が見つからないか公式版と一致しません。入手元と展開したファイルを確認してください。",
        _ => "USBip の導入を確認できません。Windows のインストール状況と管理者権限を確認してください。"
    };
}
