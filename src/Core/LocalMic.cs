using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;

namespace SumiMic.Core;

// Minimal USB/IP 1.1.1 device side for one capture-only USB Audio device.
// The driver imports the private bus directly. There is no device discovery,
// network-facing socket, USB forwarding, or route to the physical mic.
internal sealed class LocalMic : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Thread _worker;
    private readonly object _gate = new();
    private volatile bool _disposed, _connected;
    private TcpClient? _client;
    private volatile AudioPump? _pump;
    private volatile Exception? _error;
    internal string BusId { get; } = "1-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12));
    internal int Port { get; }
    internal bool Connected => _connected;
    internal Exception? Error => _error;
    internal void SetSource(AudioPump? pump) => _pump = pump;

    internal UsbIdentity Identity => _device.Identity;

    internal LocalMic(UsbIdentity identity)
    {
        _device = new UsbMicrophone(identity);
        _listener.ExclusiveAddressUse = true;
        _listener.Start(1);
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _worker = new Thread(Serve) { Name = "SumiMic USB audio", IsBackground = true };
        try { _worker.Start(); }
        catch { _listener.Stop(); throw; }
    }

    private void Serve()
    {
        try
        {
            using var client = _listener.AcceptTcpClient();
            lock (_gate)
            {
                if (_disposed) return;
                _client = client;
                _listener.Stop();
            }
            client.NoDelay = true;
            client.ReceiveTimeout = client.SendTimeout = 2000;
            using var stream = client.GetStream();
            Import(stream);
            _connected = true;
            Transfer(client.Client, stream);
        }
        catch (Exception e)
        {
            if (!_disposed) _error = e;
        }
        finally
        {
            _connected = false;
            _pump?.PauseOutput();
        }
    }

    private void Import(NetworkStream stream)
    {
        Span<byte> request = stackalloc byte[40];
        stream.ReadExactly(request);
        Span<byte> reply = stackalloc byte[320];
        reply.Clear();
        WriteInt32BigEndian(reply, 0x01110003);
        Span<byte> id = reply.Slice(264, 32);
        Encoding.ASCII.GetBytes(BusId, id);
        if (ReadInt32BigEndian(request) != 0x01118003 || ReadInt32BigEndian(request[4..]) != 0 ||
            !request[8..].SequenceEqual(id))
        {
            WriteInt32BigEndian(reply[4..], 1);
            stream.Write(reply[..8]);
            throw new InvalidDataException("仮想マイクの接続要求が一致しません。");
        }
        Encoding.ASCII.GetBytes("/sys/devices/virtual/usb1/" + BusId, reply[8..264]);
        WriteInt32BigEndian(reply[296..], 1); // bus
        WriteInt32BigEndian(reply[300..], 1); // device
        WriteInt32BigEndian(reply[304..], 3); // USB_SPEED_HIGH
        WriteUInt16BigEndian(reply[308..], Identity.Vid);
        WriteUInt16BigEndian(reply[310..], Identity.Pid);
        WriteUInt16BigEndian(reply[312..], 0x0100);
        reply[317] = 1; // current configuration
        reply[318] = 1; // number of configurations
        reply[319] = 2; // number of interfaces
        stream.Write(reply);
    }

    private sealed class TransferSlot
    {
        internal int Sequence, Frame, Packets;
        internal byte[] Layout = [];
        internal long Due;
    }

    private const int Header = 48, MaxPackets = 1024, Descriptor = 16;
    private readonly UsbMicrophone _device;
    private readonly TransferSlot[] _pending = Enumerable.Range(0, 32).Select(_ => new TransferSlot()).ToArray();
    private int _count;
    private long _clock;
    private readonly byte[] _reply = new byte[Header + MaxPackets * (UsbMicrophone.BytesPerMs + Descriptor)];

    private void Transfer(Socket socket, NetworkStream stream)
    {
        Span<byte> header = stackalloc byte[Header];
        var buffer = new byte[ushort.MaxValue];
        while (!_disposed)
        {
            long now = Stopwatch.GetTimestamp();
            if (_count > 0 && _pending[0].Due <= now)
            {
                Complete(stream, Remove(0));
                continue;
            }
            // Wake for control requests and unlinks even when many reads are
            // pending. A host may keep the device open without capturing.
            int timeout = _count == 0 ? 100000 : (int)Math.Clamp(
                (_pending[0].Due - now) * 1000000L / Stopwatch.Frequency, 1, 100000);
            if (!socket.Poll(timeout, SelectMode.SelectRead)) continue;
            stream.ReadExactly(header);
            int command = ReadInt32BigEndian(header);
            int sequence = ReadInt32BigEndian(header[4..]);
            if (command == 2) // CMD_UNLINK
            {
                int target = ReadInt32BigEndian(header[20..]);
                int status = 0;
                for (int i = 0; i < _count; ++i)
                {
                    if (_pending[i].Sequence != target) continue;
                    Remove(i);
                    _clock = _count == 0 ? 0 : _pending[_count - 1].Due;
                    status = -104; // -ECONNRESET
                    break;
                }
                Response(sequence, status, 0, 4);
                stream.Write(_reply, 0, Header);
                continue;
            }
            if (command != 1) throw new InvalidDataException("Unknown USB/IP command");
            int direction = ReadInt32BigEndian(header[12..]);
            int endpoint = ReadInt32BigEndian(header[16..]);
            int length = ReadInt32BigEndian(header[24..]);
            int packets = ReadInt32BigEndian(header[32..]);
            if (direction is not (0 or 1) || length < 0 || packets is < -1 or > MaxPackets)
                throw new InvalidDataException("Invalid USB/IP transfer size");
            if (endpoint == 1 && direction == 1 && packets > 0)
            {
                Queue(stream, sequence, ReadInt32BigEndian(header[28..]), packets, length);
                continue;
            }
            if (endpoint != 0 || packets > 0 || length > buffer.Length)
                throw new InvalidDataException("Unsupported USB/IP endpoint");
            var payload = buffer.AsSpan(0, direction == 0 ? length : 0);
            if (!payload.IsEmpty) stream.ReadExactly(payload);
            var setup = header[40..];
            int result = _device.Control(setup, payload, _reply.AsSpan(Header, direction == 1 ? length : 0));
            if (result >= 0 && ((setup[0] == 1 && setup[1] == 11 && setup[2] == 0 && setup[4] == 1)
                || (setup[0] == 0 && setup[1] == 9) || (setup[0] == 0x23 && setup[1] == 3)))
            {
                _clock = 0;
                _pump?.PauseOutput();
            }
            int bytes = result < 0 ? 0 : direction == 1 ? result : length;
            Response(sequence, Math.Min(0, result), bytes);
            stream.Write(_reply, 0, Header + (direction == 1 ? bytes : 0));
        }
    }

    private void Response(int sequence, int status, int bytes, int command = 3)
    {
        Span<byte> header = _reply.AsSpan(0, Header);
        header.Clear();
        WriteInt32BigEndian(header, command);
        WriteInt32BigEndian(header[4..], sequence);
        WriteInt32BigEndian(header[20..], status);
        WriteInt32BigEndian(header[24..], bytes);
    }

    private void Queue(NetworkStream stream, int sequence, int frame, int packets, int length)
    {
        if (_count == _pending.Length || length > packets * 1024)
            throw new InvalidDataException("USB microphone queue full");
        var slot = _pending[_count++];
        slot.Sequence = sequence;
        slot.Frame = frame;
        slot.Packets = packets;
        int size = Descriptor * packets;
        if (slot.Layout.Length < size) slot.Layout = new byte[size];
        stream.ReadExactly(slot.Layout.AsSpan(0, size));
        for (int i = 0; i < packets; ++i)
        {
            Span<byte> packet = slot.Layout.AsSpan(i * Descriptor, Descriptor);
            int offset = ReadInt32BigEndian(packet);
            int limit = ReadInt32BigEndian(packet[4..]);
            if (offset < 0 || limit < UsbMicrophone.BytesPerMs || limit > length || offset > length - limit)
                throw new InvalidDataException("Invalid USB audio packet");
            WriteInt32BigEndian(packet[8..], UsbMicrophone.BytesPerMs);
            WriteInt32BigEndian(packet[12..], 0);
        }
        long now = Stopwatch.GetTimestamp();
        if (_clock < now - Stopwatch.Frequency / 10) _clock = now;
        _clock += packets * Stopwatch.Frequency / 1000;
        slot.Due = _clock;
    }

    private TransferSlot Remove(int index)
    {
        var slot = _pending[index];
        --_count;
        Array.Copy(_pending, index + 1, _pending, index, _count - index);
        _pending[_count] = slot;
        return slot;
    }

    private void Complete(NetworkStream stream, TransferSlot slot)
    {
        int bytes = slot.Packets * UsbMicrophone.BytesPerMs;
        Response(slot.Sequence, 0, bytes);
        WriteInt32BigEndian(_reply.AsSpan(28), slot.Frame);
        WriteInt32BigEndian(_reply.AsSpan(32), slot.Packets);
        _device.Render(_reply.AsSpan(Header, bytes), _pump);
        slot.Layout.AsSpan(0, slot.Packets * Descriptor).CopyTo(_reply.AsSpan(Header + bytes));
        try { stream.Write(_reply, 0, Header + bytes + slot.Packets * Descriptor); }
        finally { _reply.AsSpan(Header, bytes).Clear(); }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _pump = null;
            _listener.Stop();
            _client?.Dispose();
        }
        _worker.Join();
        Array.Clear(_reply);
    }
}
