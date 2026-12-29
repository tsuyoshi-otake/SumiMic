using System.ComponentModel;
using System.Diagnostics;
using SumiMic;
using Result = SumiMic.DriverSetup.Result;
using State = SumiMic.DriverSetup.State;

internal static class DriverSetupChecks
{
    internal static void Run(string file)
    {
        // The fake process runner never starts the vendor installer.
        int launched = 0;
        int exitCode = 0;
        bool cancel = false;
        State initial = State.Missing, after = State.Installed;
        ProcessStartInfo? command = null;
        Task<int> Launch(ProcessStartInfo info)
        {
            ++launched;
            command = info;
            if (cancel) throw new Win32Exception(1223);
            return Task.FromResult(exitCode);
        }
        void Check(Result expected, int calls, string? path = null)
        {
            launched = 0;
            var result = DriverSetup.Run(path ?? file, () => launched == 0 ? initial : after, Launch)
                .GetAwaiter().GetResult();
            if (result != expected || calls != launched)
                throw new Exception($"Driver setup expected {expected}/{calls}, got {result}/{launched}");
            if (string.IsNullOrWhiteSpace(DriverSetup.Message(result))) throw new Exception("Missing setup message");
        }
        initial = State.Installed;
        Check(Result.Ready, 0);
        initial = State.Registered;
        Check(Result.Existing, 0);
        initial = State.Missing;
        Check(Result.BadFile, 0, file + ".missing");
        var tmp = Directory.CreateTempSubdirectory("SumiMic-check-");
        string bad = Path.Combine(tmp.FullName, "changed.exe");
        try
        {
            File.WriteAllText(bad, "Not the pinned installer");
            Check(Result.BadFile, 0, bad);
        }
        finally { File.Delete(bad); tmp.Delete(); }
        Check(Result.Ready, 1);
        if (command is not { UseShellExecute: true, Verb: "runas" } || command.FileName != file ||
            !command.ArgumentList.SequenceEqual(new[] { "/SP-", "/SILENT", "/NORESTART", "/RESTARTEXITCODE=3010",
            "/NOCLOSEAPPLICATIONS", "/NORESTARTAPPLICATIONS", "/NOICONS", "/COMPONENTS=main,client", "/TASKS=vcredist" }))
            throw new Exception("Unexpected driver command or automatic restart");
        exitCode = 3010;
        Check(Result.Restart, 1);
        after = State.Missing;
        Check(Result.Failed, 1);
        exitCode = 0;
        Check(Result.Failed, 1);
        exitCode = 4;
        Check(Result.Failed, 1);
        exitCode = 5;
        Check(Result.Cancelled, 1);
        cancel = true;
        Check(Result.Cancelled, 1);
        Console.WriteLine("Setup integrity, existing installs, minimal components, cancel, failure and restart OK (mock runner)");
    }
}
