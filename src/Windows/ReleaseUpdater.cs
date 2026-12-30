using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace SumiMic;

internal sealed record ReleaseAsset(Version Version, string Name, string Url, long Size, string Sha256);

// Ask only for the latest stable release of this repository. Never run a URL,
// a command line or a filename supplied by a release description.
internal static class ReleaseUpdater
{
    internal const string Repository = "tsuyoshi-otake/sumi-mic";
    private const string LegacyRepository = "tsuyoshi-otake/SumiMic";
    // Pin the GitHub repository ID so that a rename cannot break update
    // discovery or make a newly created repository at the old name trusted.
    private const string Latest = "https://api.github.com/repositories/1516492364/releases/latest";
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(10) };
    internal static readonly Version Current = Version.Parse(typeof(App).Assembly.GetName().Version!.ToString(3));
    internal static string Folder => Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "SumiMic", "Updates");

    internal static ReleaseAsset? Parse(JsonElement root, Version current)
    {
        string? tag = root.GetProperty("tag_name").GetString();
        if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean() ||
            tag == null || !tag.StartsWith('v') || !Version.TryParse(tag.AsSpan(1), out var v) ||
            v.Build < 0 || v.Revision >= 0 || tag != "v" + v) throw new InvalidDataException();
        if (v <= current) return null;
        string name = $"SumiMic-{v}-Setup-x64.exe";
        string path = $"/releases/download/{tag}/{name}";
        foreach (var item in root.GetProperty("assets").EnumerateArray())
        {
            if (item.GetProperty("name").GetString() != name) continue;
            string? hash = item.GetProperty("digest").GetString();
            long size = item.GetProperty("size").GetInt64();
            string? url = item.GetProperty("browser_download_url").GetString();
            if (item.GetProperty("state").GetString() != "uploaded" ||
                (url != $"https://github.com/{Repository}{path}" && url != $"https://github.com/{LegacyRepository}{path}") ||
                size is <= 0 or > 536870912 || hash is not { Length: 71 } ||
                !hash.StartsWith("sha256:", StringComparison.Ordinal) || !hash[7..].All(char.IsAsciiHexDigit))
                throw new InvalidDataException();
            return new(v, name, url, size, hash[7..]);
        }
        throw new InvalidDataException();
    }

    private static async Task<HttpResponseMessage> Get(string url, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("SumiMic", Current.ToString()));
        var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (response.IsSuccessStatusCode && response.RequestMessage?.RequestUri?.Scheme == "https") return response;
        response.Dispose();
        throw new HttpRequestException(null, null, response.StatusCode);
    }

    private static async Task<HttpResponseMessage> GetLatest(CancellationToken token)
    {
        try { return await Get(Latest, token); }
        catch (HttpRequestException ex) when (ex.StatusCode is System.Net.HttpStatusCode.BadGateway
            or System.Net.HttpStatusCode.ServiceUnavailable or System.Net.HttpStatusCode.GatewayTimeout)
        {
            await Task.Delay(1000, token);
            return await Get(Latest, token);
        }
    }

    internal static async Task<ReleaseAsset?> Check(CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        using var response = await GetLatest(deadline.Token);
        await response.Content.LoadIntoBufferAsync(2_000_000, deadline.Token);
        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(deadline.Token));
        return Parse(json.RootElement, Current);
    }

    internal static async Task CopyVerified(Stream input, Stream output, long size, string expected,
        IProgress<int> progress, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        long total = 0;
        int previous = -1;
        int n;
        while ((n = await input.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
        {
            total += n;
            if (total > size) throw new InvalidDataException();
            hash.AppendData(buffer, 0, n);
            await output.WriteAsync(buffer.AsMemory(0, n), token).ConfigureAwait(false);
            int percent = (int)(100 * total / size);
            if (percent != previous) progress.Report(previous = percent);
        }
        if (total != size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
    }

    internal static async Task DownloadAndStart(ReleaseAsset asset, IProgress<int> progress,
        Func<bool> idle, bool hidden, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(10));
        using var response = await Get(asset.Url, deadline.Token);
        await using var source = await response.Content.ReadAsStreamAsync(deadline.Token);
        Directory.CreateDirectory(Folder);
        string file = Path.Combine(Folder, asset.Name);
        bool started = false;
        try
        {
            await using (var target = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None,
                81920, FileOptions.Asynchronous))
                await CopyVerified(source, target, asset.Size, asset.Sha256, progress, deadline.Token);
            deadline.Token.ThrowIfCancellationRequested();
            if (!idle()) throw new InvalidOperationException();
            var info = new ProcessStartInfo(file) { UseShellExecute = false, WorkingDirectory = Folder };
            info.ArgumentList.Add("/S");
            info.ArgumentList.Add("/UPDATE");
            if (hidden) info.ArgumentList.Add("/TRAY");
            using var process = Process.Start(info) ?? throw new IOException();
            started = true;
        }
        finally
        {
            if (!started) File.Delete(file);
        }
    }

    internal static void CleanUp()
    {
        try
        {
            // Only remove the exact package whose installation has completed.
            File.Delete(Path.Combine(Folder, $"SumiMic-{Current}-Setup-x64.exe"));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
