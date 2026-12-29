using System.Globalization;

namespace SumiMic.Core;

// A device has no implicit VID/PID. The owner supplies both words at setup.
internal sealed record UsbIdentity
{
    internal ushort Vid { get; }
    internal ushort Pid { get; }
    internal string Instance { get; }

    private UsbIdentity(ushort vid, ushort pid)
    {
        Vid = vid;
        Pid = pid;
        Instance = $@"USB\VID_{vid:X4}&PID_{pid:X4}\{UsbMicrophone.Serial}";
    }

    internal static UsbIdentity? Parse(string? value)
    {
        if (value is not { Length: 9 } || value[4] != ':') return null;
        for (int i = 0; i < value.Length; ++i)
            if (i != 4 && !char.IsAsciiHexDigit(value[i])) return null;
        var vid = ushort.Parse(value.AsSpan(0, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var pid = ushort.Parse(value.AsSpan(5), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return vid is 0 or 0xFFFF ? null : new UsbIdentity(vid, pid);
    }

    public override string ToString() => $"{Vid:X4}:{Pid:X4}";
}
