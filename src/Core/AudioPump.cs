using System.Diagnostics;

namespace SumiMic.Core;

// The WASAPI callbacks never run the model and never wait for inference.
// A single worker owns its recurrent state. All queues are bounded.
public sealed class AudioPump : IDisposable
{
    private readonly object _gate = new();
    private readonly Fifo _capture, _playback;
    private readonly IFilter _filter;
    private float _strength, _gain, _correction;
    private bool _autoLevel;
    private readonly Thread _worker;
    private readonly int _prebuffer;
    private bool _stopped, _playing;
    private Exception? _failure;
    private float _inPeak, _outPeak;
    private double _ms;
    private int _gaps;
    private long _ticks = Environment.TickCount64, _renderTicks = Environment.TickCount64;
    public float Gain { get => Volatile.Read(ref _gain); set => Volatile.Write(ref _gain, Math.Clamp(value, 0, 2)); }
    public float Strength { get => Volatile.Read(ref _strength); set => Volatile.Write(ref _strength, Math.Clamp(value, 0, 1)); }

    public bool AutoLevel { get => Volatile.Read(ref _autoLevel); set => Volatile.Write(ref _autoLevel, value); }

    public AudioPump(IFilter filter, float strength, float gain, bool autoLevel = false)
    {
        _filter = filter;
        AutoLevel = autoLevel;
        Strength = Math.Clamp(strength, 0, 1);
        Gain = Math.Clamp(gain, 0, 2);
        int block = filter.BlockSamples;
        _capture = new Fifo(Math.Max(4800, block * 4));
        // Allow two more 10 ms periods of WASAPI jitter for DPDFNet2.
        // A longer VoxLock block is queued whole before playback starts.
        _prebuffer = Math.Max(1440, block + 480);
        _playback = new Fifo(Math.Max(4800, block * 4));
        _worker = new Thread(Work) { Name = "SumiMic inference", IsBackground = true };
        _worker.Start();
    }

    public (float input, float output, double ms, int gaps, Exception? error, float correction) Status()
    {
        lock (_gate)
        {
            if (!_stopped && Environment.TickCount64 - _ticks > 4000)
                Fail(new TimeoutException("マイクの入力が途切れました。接続を確認してください。"));
            if (!_stopped && Environment.TickCount64 - _renderTicks > 4000)
                Fail(new TimeoutException("仮想ケーブルへの出力が途切れました。接続を確認してください。"));
            var meter = (_inPeak, _outPeak, _ms, _gaps, _failure, _correction);
            _inPeak = _outPeak = 0;
            return meter;
        }
    }

    private void Fail(Exception e)
    {
        _failure = e;
        _stopped = true;
        _playback.Clear();
        _capture.Clear();
        Monitor.PulseAll(_gate);
    }

    public void Push(ReadOnlySpan<float> input)
    {
        if (input.IsEmpty) return;
        float peak = 0;
        foreach (float value in input) peak = Math.Max(peak, MathF.Abs(value));
        lock (_gate)
        {
            if (_stopped) return;
            if (!float.IsFinite(peak))
            {
                Fail(new InvalidDataException("音声入力に異常があります。マイクを確認してください。"));
                return;
            }
            _inPeak = Math.Max(peak, _inPeak);
            _ticks = Environment.TickCount64;
            // A backlog must not become a delayed conversation. Never bypass
            // the model. A visible stop is preferable to passing raw speech.
            if (input.Length > _capture.Free)
            {
                Fail(new InvalidOperationException(_filter.BlockSamples == 1920
                    ? "処理が追いつきません。VoxLock の「負荷優先」を試してください。"
                    : "負荷が高いため送信を停止しました。他のアプリを閉じて再開してください。"));
                return;
            }
            _capture.Write(input);
            Monitor.Pulse(_gate);
        }
    }

    public void PullStereo(Span<float> pairs)
    {
        pairs.Clear();
        lock (_gate)
        {
            if (_stopped) return;
            _renderTicks = Environment.TickCount64;
            if (!_playing && _playback.Count < Math.Max(_prebuffer, pairs.Length / 2)) return;
            _playing = true;
            int n = Math.Min(pairs.Length / 2, _playback.Count);
            _playback.Stereo(pairs[..(2 * n)]);
            if (n < pairs.Length / 2)
            {
                _gaps++;
                _playing = false;
            }
        }
    }

    private void Work()
    {
        int n = _filter.BlockSamples;
        var x = new float[n];
        var y = new float[n];
        try
        {
            while (true)
            {
                lock (_gate)
                {
                    while (!_stopped && _capture.Count < n) Monitor.Wait(_gate);
                    if (_stopped) break;
                    _capture.Read(x);
                }
                long start = Stopwatch.GetTimestamp();
                float peak = _filter.Process(x, y, Strength, Gain, AutoLevel);
                double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                lock (_gate)
                {
                    if (_stopped) break;
                    if (n > _playback.Free)
                    {
                        // A render clock can drift relative to a USB microphone.
                        _playback.Drop(n);
                        _gaps++;
                    }
                    _playback.Write(y);
                    _ms = _ms == 0 ? ms : .92 * _ms + .08 * ms;
                    _correction = _filter.CorrectionDb;
                    _outPeak = Math.Max(peak, _outPeak);
                }
            }
        }
        catch (Exception e)
        {
            lock (_gate) Fail(e);
        }
        finally { Array.Clear(x); Array.Clear(y); }
    }

    public void Silence()
    {
        lock (_gate)
        {
            _stopped = true;
            _playback.Clear();
            _capture.Clear();
            Monitor.PulseAll(_gate);
        }
    }

    public void Dispose()
    {
        Silence();
        _worker.Join();
    }

    private sealed class Fifo(int capacity)
    {
        private readonly float[] _buf = new float[capacity];
        private int _read;
        public int Count { get; private set; }
        public int Free => _buf.Length - Count;
        public void Clear() { _read = Count = 0; Array.Clear(_buf); }
        public void Write(ReadOnlySpan<float> x)
        {
            int at = (_read + Count) % _buf.Length;
            int n = Math.Min(x.Length, _buf.Length - at);
            x[..n].CopyTo(_buf.AsSpan(at));
            x[n..].CopyTo(_buf);
            Count += x.Length;
        }
        public void Read(Span<float> y)
        {
            int n = Math.Min(y.Length, _buf.Length - _read);
            _buf.AsSpan(_read, n).CopyTo(y);
            _buf.AsSpan(0, y.Length - n).CopyTo(y[n..]);
            Drop(y.Length);
        }
        public void Drop(int n)
        {
            Count -= n;
            _read = (_read + n) % _buf.Length;
        }
        public void Stereo(Span<float> y)
        {
            for (int i = 0; i < y.Length; i += 2)
            {
                float v = _buf[_read++];
                y[i] = y[i+1] = v;
                if (_read == _buf.Length) _read = 0;
            }
            Count -= y.Length / 2;
        }
    }
}
