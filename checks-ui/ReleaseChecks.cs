using Microsoft.Win32;
using System.Security.Cryptography;
using System.Text.Json;
using SumiMic;
using SumiMic.Core;

internal static class ReleaseChecks
{
    internal static async Task Run()
    {
        byte[] bytes = [4, 15, 16, 23, 42];
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var current = new Version(0, 7, 0);
        const string name = "SumiMic-0.7.1-Setup-x64.exe";
        string link = $"https://github.com/{ReleaseUpdater.Repository}/releases/download/v0.7.1/{name}";
        JsonElement Json(string url, string digest, bool prerelease = false) =>
            JsonSerializer.SerializeToElement(new { draft = false, prerelease, tag_name = "v0.7.1",
                assets = new[] { new { name, browser_download_url = url, size = bytes.Length, digest, state = "uploaded" } } });
        var valid = Json(link, "sha256:" + hash);
        var newer = ReleaseUpdater.Parse(valid, current);
        if (newer?.Name != name || ReleaseUpdater.Parse(valid, newer.Version) != null ||
            ReleaseUpdater.Parse(valid, new Version(0, 8, 0)) != null) throw new Exception("Version ordering");
        string legacy = link.Replace(ReleaseUpdater.Repository, "tsuyoshi-otake/SumiMic");
        if (ReleaseUpdater.Parse(Json(legacy, "sha256:" + hash), current)?.Url != legacy)
            throw new Exception("Previous repository release URL");
        foreach (var invalid in new[] { Json(link.Replace("tsuyoshi-otake", "other"), "sha256:" + hash),
                 Json(link.Replace("sumi-mic", "sumi-mic-2"), "sha256:" + hash), Json(link, "sha256:" + hash, true), Json(link + "?other", "sha256:" + hash),
                 Json(link.Replace("github.com", "example.org"), "sha256:" + hash), Json(link, "") })
        {
            try { ReleaseUpdater.Parse(invalid, current); throw new Exception("Unexpected release"); }
            catch (InvalidDataException) { }
        }
        async Task<byte[]> Copy(byte[] input)
        {
            using var output = new MemoryStream();
            await ReleaseUpdater.CopyVerified(new MemoryStream(input), output, bytes.Length, hash,
                new Progress<int>(), CancellationToken.None);
            return output.ToArray();
        }
        if (!(await Copy(bytes)).SequenceEqual(bytes)) throw new Exception("Unexpected payload");
        foreach (var invalid in new byte[][] { [..bytes, 0], bytes[..^1], [0, ..bytes[1..]] })
        {
            try { await Copy(invalid); throw new Exception("Bad update accepted"); }
            catch (InvalidDataException) { }
        }
        Console.WriteLine("Release version, stable channel, exact asset URL, size and SHA-256 validation OK");
    }

    internal static void WindowsProfile(string folder)
    {
        var store = new VoiceStore(folder);
        if (store.Exists) throw new Exception("Use an empty temporary test folder");
        var profile = new VoiceProfile("Test-mic-only", Enumerable.Repeat(0.014f, 48000).ToArray());
        try
        {
            store.Save(profile);
            var restored = store.Load()!;
            if (restored.Microphone != profile.Microphone || !profile.Sample.SequenceEqual(restored.Sample))
                throw new Exception("DPAPI round-trip");
            Console.WriteLine("Windows per-user protected profile round trip OK");
        }
        finally { store.Delete(); }
        if (store.Exists) throw new Exception("Profile not deleted");
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        string keyName = @"Software\SumiMic-Test-" + Guid.NewGuid().ToString("N");
        try
        {
            var resume = new ResumeStore(keyName);
            var wanted = new StreamResume("test mic", UsbAudio.Id, "AB12:CD34", true, true,
                StreamResume.Profile(profile.Sample), 160, 70, 0, true);
            resume.Write(wanted);
            if (resume.Take() != wanted || resume.Take() != null) throw new Exception("Stream restore");
            resume.Write(wanted);
            resume.Write(null);
            if (resume.Take() != null) throw new Exception("Stream stop");
            using var key = Registry.CurrentUser.CreateSubKey(keyName);
            if (DesktopSettings.ReadSeparation(keyName) != VoiceSeparation.Standard) throw new Exception("fresh default");
            key.SetValue("OverlapFocus", 0);
            if (DesktopSettings.ReadSeparation(keyName) != VoiceSeparation.Standard) throw new Exception("legacy opt-out");
            key.SetValue("OverlapFocus", 1);
            if (DesktopSettings.ReadSeparation(keyName) != VoiceSeparation.Focus) throw new Exception("legacy opt-in");
            key.SetValue("VoiceSeparation", 2);
            if (DesktopSettings.ReadSeparation(keyName) != VoiceSeparation.MultiTalker) throw new Exception("saved selection");
            Console.WriteLine("Windows standard voice default and saved selection precedence OK");
            key.SetValue("ActiveStreamV1", new byte[] { 1, 2, 3 }, RegistryValueKind.Binary);
            try { resume.Take(); throw new Exception("Invalid stream state accepted"); }
            catch (CryptographicException) { }
            if (resume.Take() != null) throw new Exception("Invalid record retained");
            Console.WriteLine("Windows DPAPI stream settings, single-use restore and stop OK");
        }
        finally { Registry.CurrentUser.DeleteSubKey(keyName, false); }
    }
}
