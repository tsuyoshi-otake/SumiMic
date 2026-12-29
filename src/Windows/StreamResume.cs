using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32;
using SumiMic.Core;

namespace SumiMic;

// Only a confirmed, still-active stream has a record. Never store audio here.
internal sealed record StreamResume(string InputId, string OutputId, string? UsbId, bool Voice, bool Noise,
    string? ProfileId, int BlockMs, int Strength, int Gain, bool AutoLevel, bool OverlapFocus = false,
    bool MultiTalker = false, bool Unfiltered = false)
{
    internal static string Profile(float[] sample) =>
        Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(sample.AsSpan())));

    internal bool Matches(Device? input, Device? output, UsbIdentity? identity, float[]? savedVoice) =>
        !string.IsNullOrEmpty(InputId) && input?.Id == InputId &&
        !string.IsNullOrEmpty(OutputId) && output is { NeedsSetup: false } && output.Id == OutputId &&
        (OutputId != UsbAudio.Id || (identity != null && identity.ToString() == UsbId)) &&
        (!MultiTalker || (Voice && !OverlapFocus)) &&
        (!OverlapFocus || Voice) &&
        // Older or invalid all-off records never grant permission to send raw audio.
        (Unfiltered ? !Noise && !Voice && ProfileId == null : Noise || Voice) &&
        (!Voice || (savedVoice != null && Profile(savedVoice) == ProfileId)) &&
        BlockMs is 40 or 80 or 160 && Strength is >= 0 and <= 100 && Gain is >= 0 and <= 150;
}

internal interface IResumeStore
{
    StreamResume? Take();
    void Write(StreamResume? stream);
}

internal sealed class ResumeStore(string keyName = DesktopSettings.Key) : IResumeStore
{
    private const string Value = "ActiveStreamV1";

    public StreamResume? Take()
    {
        if (!OperatingSystem.IsWindows()) return null;
        using var key = Registry.CurrentUser.OpenSubKey(keyName, writable: true);
        if (key?.GetValue(Value) is not { } value) return null;
        // Consume before opening any device. A failed or interrupted start
        // cannot retry on a refresh, an update, or another launch.
        key.DeleteValue(Value);
        if (value is not byte[] { Length: > 0 and <= 32768 } blob) throw new InvalidDataException();
        byte[] data = ProtectedData.Unprotect(blob, null, DataProtectionScope.CurrentUser);
        try { return Decode(data); }
        finally { CryptographicOperations.ZeroMemory(data); }
    }

    // v0.7.6 stored the experimental mode separately in the protected
    // resume record. Never interpret it as a request for the standard mode.
    internal static StreamResume Decode(ReadOnlyMemory<byte> data)
    {
        using var document = JsonDocument.Parse(data);
        var stream = document.Deserialize<StreamResume>() ?? throw new InvalidDataException();
        if (!document.RootElement.TryGetProperty("SepFormer", out var legacy) || !legacy.GetBoolean())
            return stream;
        if (!stream.Voice || stream.OverlapFocus || stream.MultiTalker) throw new InvalidDataException();
        return stream with { MultiTalker = true };
    }

    public void Write(StreamResume? stream)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var key = Registry.CurrentUser.CreateSubKey(keyName);
        if (stream == null) { key.DeleteValue(Value, false); return; }
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(stream);
        try
        {
            var blob = ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
            key.SetValue(Value, blob, RegistryValueKind.Binary);
        }
        finally { CryptographicOperations.ZeroMemory(data); }
    }
}
