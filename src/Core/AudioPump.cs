using System.Diagnostics;

namespace SumiMic.Core;

// The WASAPI callbacks never run the model and never wait for inference.
// A single worker owns its recurrent state. All queues are bounded.
public sealed class AudioPump : IDisposable
{
    private readonly object _gate = new();
    private readonly SampleQueue _capture;
    private readonly PlayoutBuffer _playback;
    private readonly IFilter _filter;
    private float _strength, _gain, _correction;
    private bool _autoLevel;
    private readonly Thread _worker;
    private readonly bool _onDemand;
    private bool _stopped, _reading;
    private Exception? _failure;
    private float _inPeak, _outPeak;
    private double _ms;
    private long _ticks = Environment.TickCount64, _renderTicks = Environment.TickCount64;
    public float Gain { get => Volatile.Read(ref _gain); set => Volatile.Write(ref _gain, Math.Clamp(value, 0, 2)); }
    public float Strength { get => Volatile.Read(ref _strength); set => Volatile.Write(ref _strength, Math.Clamp(value, 0, 1)); }

    public bool AutoLevel { get => Volatile.Read(ref _autoLevel); set => Volatile.Write(ref _autoLevel, value); }

    public AudioPump(IFilter filter, float strength, float gain, bool autoLevel = false, DspMode mode = DspMode.Auto, bool onDemand = false)
    {
        _filter = filter;
        _onDemand = onDemand;
        AutoLevel = autoLevel;
        Strength = Math.Clamp(strength, 0, 1);
        Gain = Math.Clamp(gain, 0, 2);
        int block = filter.BlockSamples;
        // Capacity covers short scheduling stalls. It is not a startup delay.
        _capture = new SampleQueue(PlayoutBuffer.Capacity(block));
        _playback = new PlayoutBuffer(block, Dsp.Get(mode));
        _worker = new Thread(Work) { Name = "SumiMic inference", IsBackground = true };
        _worker.Start();
    }

    public (float input, float output, double ms, int gaps, Exception? error, float correction, int queuedMs) Status()
    {
        lock (_gate)
        {
            if (!_stopped && Environment.TickCount64 - _ticks > 4000)
                Fail(new TimeoutException("マイクの入力が途切れました。接続を確認してください。"));
            if (!_stopped && !_onDemand && Environment.TickCount64 - _renderTicks > 4000)
                Fail(new TimeoutException("仮想ケーブルへの出力が途切れました。接続を確認してください。"));
            var meter = (_inPeak, _outPeak, _ms, _playback.Gaps, _failure, _correction, _playback.Count / 48);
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
                Fail(new InvalidOperationException(_filter.BlockSamples switch
                {
                    1920 => "処理が追いつきません。VoxLock の「標準　80 ms」を試してください。",
                    3840 => "処理が追いつきません。VoxLock の「省CPU　160 ms」を試してください。",
                    _ => "負荷が高いため送信を停止しました。他のアプリを閉じて再開してください。"
                }));
                return;
            }
            _capture.Write(input);
            Monitor.Pulse(_gate);
        }
    }

    public void PullStereo(Span<float> pairs)
    {
        lock (_gate)
        {
            if (_stopped) { pairs.Clear(); return; }
            _renderTicks = Environment.TickCount64;
            _playback.ReadStereo(pairs);
        }
    }

    // A USB microphone has no render clock while no call is using it.
    // Keep the model warm, but do not retain speech from before the call.
    internal void PullMono(Span<float> mono)
    {
        lock (_gate)
        {
            if (_stopped) { mono.Clear(); return; }
            long now = Environment.TickCount64;
            if (_onDemand && now - _renderTicks > 200) _playback.Clear();
            _reading = true;
            _renderTicks = now;
            _playback.ReadMono(mono);
        }
    }

    internal void PauseOutput()
    {
        lock (_gate)
        {
            _reading = false;
            _playback.Clear();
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
                    if (_onDemand && _reading && Environment.TickCount64 - _renderTicks > 200)
                    {
                        _reading = false;
                        _playback.Clear();
                    }
                    if (!_onDemand || _reading) _playback.Write(y);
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
}
