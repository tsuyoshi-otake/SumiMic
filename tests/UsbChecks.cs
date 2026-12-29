using System.Net;
using System.Net.Sockets;
using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;
using SumiMic.Core;

static class UsbChecks
{
    private sealed class Half : IFilter
    {
        public int BlockSamples => 480;
        public float CorrectionDb => 0;
        public void Dispose() { }
        public float Process(ReadOnlySpan<float> x, Span<float> y, float strength, float gain, bool autoLevel = false)
        {
            for (int i = 0; i < x.Length; i++) y[i] = x[i] * .5f;
            return Math.Abs(y[0]);
        }
    }
    private static void Check(bool ok, string what)
    {
        if (!ok) throw new Exception("USB " + what);
    }

    private static TcpClient Connect(LocalMic mic, bool match)
    {
        var peer = new TcpClient { ReceiveTimeout = 5000, SendTimeout = 5000, NoDelay = true };
        peer.Connect(IPAddress.Loopback, mic.Port);
        var s = peer.GetStream();
        var buf = new byte[320];
        WriteInt32BigEndian(buf, 0x01118003);
        Encoding.ASCII.GetBytes(match ? mic.BusId : "unrelated", buf.AsSpan(8));
        s.Write(buf, 0, 40);
        s.ReadExactly(buf.AsSpan(0, 8));
        Check(ReadInt32BigEndian(buf) == 0x01110003 && ReadInt32BigEndian(buf.AsSpan(4)) == (match ? 0 : 1), "import");
        if (match)
        {
            s.ReadExactly(buf.AsSpan(8));
            Check(ReadUInt16BigEndian(buf.AsSpan(308)) == mic.Identity.Vid &&
                ReadUInt16BigEndian(buf.AsSpan(310)) == mic.Identity.Pid, "configured import ID");
            Check(ReadInt32BigEndian(buf.AsSpan(304)) == 3 && buf[319] == 2, "import full device");
        }
        return peer;
    }

    public static void Run()
    {
        foreach (var invalid in new string?[] { null, "", "1:2", "0000:0001", "FFFF:1234", "ab01:12x3",
                    "abcd:12345", "abcd 1234", "abcd:123 ", "abcd:123\0", "0123:0x05" })
            Check(UsbIdentity.Parse(invalid) == null, "reject malformed ID");
        // High bytes on both words catch truncation in either byte order. Mock host only.
        var identity = UsbIdentity.Parse("aB12:cD34")!;
        Check(identity.ToString() == "AB12:CD34", "normalize ID");
        using (var wrong = new LocalMic(identity))
        using (var rejected = Connect(wrong, false))
            Check(!wrong.Connected, "reject other buses");

        using var pump = new AudioPump(new Half(), 1, 1, onDemand: true);
        using var mic = new LocalMic(identity);
        using var client = Connect(mic, true);
        var s = client.GetStream();
        int seq = 0;
        byte[] Request(int command, int ep, int length, bool input)
        {
            var h = new byte[48];
            WriteInt32BigEndian(h, command);
            WriteInt32BigEndian(h.AsSpan(4), ++seq);
            WriteInt32BigEndian(h.AsSpan(8), 0x10001);
            WriteInt32BigEndian(h.AsSpan(12), input ? 1 : 0);
            WriteInt32BigEndian(h.AsSpan(16), ep);
            WriteInt32BigEndian(h.AsSpan(24), length);
            return h;
        }
        byte[] Reply(int sequence, int status = 0, int type = 3)
        {
            var h = new byte[48];
            s.ReadExactly(h);
            Check(ReadInt32BigEndian(h) == type && ReadInt32BigEndian(h.AsSpan(4)) == sequence
                && ReadInt32BigEndian(h.AsSpan(20)) == status, "response header " + sequence);
            return h;
        }
        byte[] Control(byte kind, byte request, ushort value, ushort index, ushort n, byte[]? payload = null, int status = 0)
        {
            bool input = (kind & 128) != 0;
            var h = Request(1, 0, n, input);
            WriteInt32BigEndian(h.AsSpan(32), -1);
            h[40] = kind; h[41] = request;
            WriteUInt16LittleEndian(h.AsSpan(42), value);
            WriteUInt16LittleEndian(h.AsSpan(44), index);
            WriteUInt16LittleEndian(h.AsSpan(46), n);
            s.Write(h);
            if (payload != null) s.Write(payload);
            int length = ReadInt32BigEndian(Reply(seq, status).AsSpan(24));
            Check(length >= 0 && length <= n, "control size");
            var data = new byte[input ? length : 0];
            s.ReadExactly(data);
            return data;
        }
        int Submit(int packets)
        {
            var h = Request(1, 1, packets * 98, true);
            WriteInt32BigEndian(h.AsSpan(32), packets);
            s.Write(h);
            var slots = new byte[16 * packets];
            for (int i = 0; i < packets; i++)
            {
                WriteInt32BigEndian(slots.AsSpan(i*16), i*98);
                WriteInt32BigEndian(slots.AsSpan(i*16+4), 98);
            }
            s.Write(slots);
            return seq;
        }
        void Receive(int sequence, int packets, int expected)
        {
            var h = Reply(sequence);
            Check(ReadInt32BigEndian(h.AsSpan(24)) == packets*96 && ReadInt32BigEndian(h.AsSpan(32)) == packets, "PCM size");
            var pcm = new byte[96 * packets];
            s.ReadExactly(pcm);
            for (int i = 0; i < pcm.Length; i += 2)
                Check(ReadInt16LittleEndian(pcm.AsSpan(i)) == expected, "processed PCM " + expected);
            var d = new byte[16 * packets];
            s.ReadExactly(d);
            for (int i = 0; i < packets; ++i)
                Check(ReadInt32BigEndian(d.AsSpan(16*i)) == i*98 && ReadInt32BigEndian(d.AsSpan(16*i+8)) == 96,
                    "iso offsets and length");
        }
        Check(Control(128,6,0x100,0,8).Length == 8, "short descriptor");
        var device = Control(128,6,0x100,0,18);
        Check(device[7] == 64 && ReadUInt16LittleEndian(device.AsSpan(8)) == 0xAB12 &&
              ReadUInt16LittleEndian(device.AsSpan(10)) == 0xCD34, "configured device descriptor");
        var config = Control(128,6,0x200,0,255);
        Check(config.Length == ReadUInt16LittleEndian(config.AsSpan(2)) && config[4] == 2, "configuration");
        int endpoints = 0;
        for (int i = 0; i < config.Length; i += config[i])
        {
            Check(config[i] >= 2 && i + config[i] <= config.Length, "descriptor boundary");
            if (config[i+1] == 5)
            {
                ++endpoints;
                Check(config[i+2] == 0x81 && config[i+4] == 96 && config[i+6] == 4, "capture endpoint");
            }
        }
        Check(endpoints == 1, "capture only");
        Check(Encoding.Unicode.GetString(Control(128,6,0x302,0x409,255)[2..]) == "SumiMic", "USB label");
        Control(128,6,0x3ee,0,255,status:-32);
        Control(0x23,3,4,1,0);
        Check(Control(0x80,8,0,0,1)[0] == 0, "port reset");
        Control(0,9,1,0,0);
        Control(1,11,1,1,0);
        Check(Control(129,10,0,1,1)[0] == 1, "alternate");
        Control(0x22,1,256,129,3,[128,187,0]);
        Check(Control(0xa2,0x81,256,129,3).SequenceEqual(new byte[]{128,187,0}), "48 kHz");

        Receive(Submit(8), 8, 0);
        mic.SetSource(pump);
        Receive(Submit(8), 8, 0);
        pump.Push(Enumerable.Repeat(.5f, 4800).ToArray());
        Check(SpinWait.SpinUntil(() => pump.Status().queuedMs >= 80, 2000), "filter drain");
        int first = Submit(8), second = Submit(8);
        Receive(first, 8, 8192);
        Receive(second, 8, 8192);
        Control(0x21,1,256,512,1,[1]);
        Receive(Submit(8), 8, 0);
        Control(0x21,1,256,512,1,[0]);
        Receive(Submit(8), 8, 8192);
        Control(1,11,0,1,0);
        Receive(Submit(8), 8, 0);
        Control(1,11,1,1,0);
        Receive(Submit(8), 8, 0); // no speech retained between calls
        mic.SetSource(null);
        Receive(Submit(8), 8, 0);
        int cancel = Submit(256);
        var unlink = Request(2,0,0,false);
        WriteInt32BigEndian(unlink.AsSpan(20), cancel);
        s.Write(unlink);
        Reply(seq,-104,4);
        Control(1,11,0,1,0);
        client.Close();
        Check(SpinWait.SpinUntil(() => !mic.Connected, 2000), "disconnect");
        Console.WriteLine("USB/IP import, UAC1 descriptors, 48 kHz PCM, filtered samples, mute, stop, unlink and disconnect OK");
    }
}
