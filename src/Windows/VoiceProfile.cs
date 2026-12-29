using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace SumiMic;

internal sealed record VoiceProfile(string Microphone, float[] Sample);

internal interface IVoiceStore
{
    bool Exists { get; }
    VoiceProfile? Load();
    void Save(VoiceProfile profile);
    void Delete();
}

// Only an explicit save writes the three-second reference to disk. Protect the
// microphone ID as well. DPAPI binds the file to the current Windows account.
internal sealed class VoiceStore(string? directory = null) : IVoiceStore
{
    private const int Bytes = 48000 * sizeof(float);
    private readonly string _file = Path.Combine(directory ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SumiMic"), "voice-v1.dat");
    public bool Exists => File.Exists(_file);

    public VoiceProfile? Load()
    {
        if (!Exists) return null;
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        if (new FileInfo(_file).Length > Bytes + 32768) throw new InvalidDataException();
        var data = ProtectedData.Unprotect(File.ReadAllBytes(_file), null, DataProtectionScope.CurrentUser);
        try { return Decode(data); }
        finally { CryptographicOperations.ZeroMemory(data); }
    }

    internal static VoiceProfile Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length <= Bytes || data.Length > Bytes + 4096) throw new InvalidDataException();
        var samples = MemoryMarshal.Cast<byte, float>(data[..Bytes]);
        foreach (float s in samples) if (!float.IsFinite(s)) throw new InvalidDataException();
        return new VoiceProfile(new UTF8Encoding(false, true).GetString(data[Bytes..]), samples.ToArray());
    }

    internal static byte[] Encode(VoiceProfile profile)
    {
        int length = Encoding.UTF8.GetByteCount(profile.Microphone);
        if (length is < 1 or > 4096 || profile.Sample.Length != 48000) throw new InvalidDataException();
        var data = new byte[Bytes + length];
        MemoryMarshal.AsBytes(profile.Sample.AsSpan()).CopyTo(data);
        Encoding.UTF8.GetBytes(profile.Microphone, data.AsSpan(Bytes));
        return data;
    }

    public void Save(VoiceProfile profile)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        byte[] data = Encode(profile), blob;
        try { blob = ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser); }
        finally { CryptographicOperations.ZeroMemory(data); }
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        string temp = _file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, blob);
            File.Move(temp, _file, true);
        }
        finally { File.Delete(temp); }
    }

    public void Delete()
    {
        if (Exists) File.Delete(_file);
    }
}
