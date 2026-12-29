using System.Buffers.Binary;
using System.Text;

namespace SumiMic.Core;

// One high-speed USB Audio Class 1.0 capture interface. No playback endpoint.
internal sealed class UsbMicrophone
{
    internal UsbIdentity Identity { get; }
    internal const string Serial = "SUMIMIC0001";
    internal const int BytesPerMs = 48 * sizeof(short);
    private readonly byte[] _device = [
        18, 1, 0x00, 0x02, 0, 0, 0, 64, 0, 0, 0, 0,
        0x00, 0x01, 1, 2, 3, 1
    ];

    internal UsbMicrophone(UsbIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        Identity = identity;
        BinaryPrimitives.WriteUInt16LittleEndian(_device.AsSpan(8), identity.Vid);
        BinaryPrimitives.WriteUInt16LittleEndian(_device.AsSpan(10), identity.Pid);
    }

    // AC header + microphone terminal + master mute + USB streaming terminal.
    // AS alternate 0 is idle. Alternate 1 carries mono S16LE at 48 kHz.
    // At high speed bInterval=4 means eight 125 us microframes per packet.
    private static ReadOnlySpan<byte> Configuration => [
        9, 2, 109, 0, 2, 1, 0, 0x80, 25,
        9, 4, 0, 0, 0, 1, 1, 0, 2,
        9, 0x24, 1, 0, 1, 39, 0, 1, 1,
        12, 0x24, 2, 1, 1, 2, 0, 1, 0, 0, 0, 2,
        9, 0x24, 6, 2, 1, 1, 1, 0, 0,
        9, 0x24, 3, 3, 1, 1, 0, 2, 0,
        9, 4, 1, 0, 0, 1, 2, 0, 2,
        9, 4, 1, 1, 1, 1, 2, 0, 2,
        7, 0x24, 1, 3, 1, 1, 0,
        11, 0x24, 2, 1, 1, 2, 16, 1, 0x80, 0xbb, 0,
        9, 5, 0x81, 0x0d, BytesPerMs, 0, 4, 0, 0,
        7, 0x25, 1, 1, 0, 0, 0
    ];
    private static readonly string[] Names = ["", "SumiMic", "SumiMic", Serial];
    private byte _configuration, _alternate;
    private bool _muted;

    private static int Copy(ReadOnlySpan<byte> src, Span<byte> dst)
    {
        int n = Math.Min(src.Length, dst.Length);
        src[..n].CopyTo(dst);
        return n;
    }

    private int Descriptor(int type, int index, Span<byte> dst)
    {
        if (type == 1 && index == 0) return Copy(_device, dst);
        if (type == 2 && index == 0) return Copy(Configuration, dst);
        if (type == 6 && index == 0) return Copy([10, 6, 0, 2, 0, 0, 0, 64, 1, 0], dst);
        if (type == 7 && index == 0)
        {
            Span<byte> other = stackalloc byte[Configuration.Length];
            Configuration.CopyTo(other);
            other[1] = 7;
            other[^10] = 1; // full-speed interval
            return Copy(other, dst);
        }
        if (type != 3 || index >= Names.Length) return -32;
        if (index == 0) return Copy([4, 3, 9, 4], dst);
        Span<byte> text = stackalloc byte[64];
        text[0] = (byte)(2 + Encoding.Unicode.GetBytes(Names[index], text[2..]));
        text[1] = 3;
        return Copy(text[..text[0]], dst);
    }

    // USB setup packets are little-endian inside the network-order USB/IP header.
    // Return -EPIPE for unsupported requests rather than guessing a response.
    internal int Control(ReadOnlySpan<byte> setup, ReadOnlySpan<byte> payload, Span<byte> dst)
    {
        int value = BinaryPrimitives.ReadUInt16LittleEndian(setup[2..]);
        int index = BinaryPrimitives.ReadUInt16LittleEndian(setup[4..]);
        int length = BinaryPrimitives.ReadUInt16LittleEndian(setup[6..]);
        dst = dst[..Math.Min(dst.Length, length)];
        switch ((setup[0], setup[1]))
        {
            case (0x80, 6): return Descriptor(value >> 8, value & 255, dst);
            case (0x80 or 0x81 or 0x82, 0): return Copy([0,0], dst);
            case (0x00, 5): // address
            case (0x02, 1): return 0; // clear halt
            // usbip-win2 forwards a reset as SET_FEATURE(PORT_RESET).
            case (0x23, 3) when value == 4:
                _muted = false;
                _configuration = _alternate = 0;
                return 0;
            case (0x00, 9) when value <= 1:
                _configuration = (byte)value;
                _alternate = 0;
                return 0;
            case (0x80, 8): return Copy([_configuration], dst);
            case (0x01, 11) when index <= 1 && value <= index:
                if (index == 1) _alternate = (byte)value;
                return 0;
            case (0x81, 10) when index <= 1: return Copy([index == 1 ? _alternate : (byte)0], dst);
            case (0x21, 1) when index == 0x200 && value == 0x100 && payload.Length == 1:
                _muted = payload[0] != 0;
                return 0;
            case (0xa1, 0x81) when index == 0x200 && value == 0x100:
                return Copy([_muted ? (byte)1 : (byte)0], dst);
            case (0x22, 1) when index == 0x81 && value == 0x100 && payload.Length == 3:
                return payload.SequenceEqual((ReadOnlySpan<byte>)[0x80,0xbb,0]) ? 0 : -32;
            case (0xa2, 0x81 or 0x82 or 0x83) when index == 0x81 && value == 0x100:
                return Copy([0x80,0xbb,0], dst);
            case (0xa2, 0x84) when index == 0x81 && value == 0x100: return Copy([0,0,0], dst);
            default: return -32;
        }
    }

    internal void Render(Span<byte> pcm, AudioPump? pump)
    {
        if ((pcm.Length & 1) != 0) throw new ArgumentException("Incomplete 16-bit sample");
        if (pump == null || _alternate == 0) { pcm.Clear(); return; }
        Span<float> mono = stackalloc float[480];
        while (!pcm.IsEmpty)
        {
            int n = Math.Min(mono.Length, pcm.Length / 2);
            pump.PullMono(mono[..n]);
            for (int i = 0; i < n; ++i)
            {
                float x = _muted ? 0 : Math.Clamp(mono[i], -1, 1);
                BinaryPrimitives.WriteInt16LittleEndian(pcm[(i*2)..], (short)MathF.Round(x * 32767));
            }
            pcm = pcm[(2*n)..];
        }
        mono.Clear();
    }
}
