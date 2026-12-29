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
    private bool _stopped, _reading, _reset, _suspended;
    private readonly int _idleMs, _blockSamples;
    private const int ReaderTimeoutMs = 200, StandbyMs = 30_000;
    internal VoiceEngine Engine => _filter.Engine;
    internal int BlockMs => _blockSamples / 48;
    private Exception? _failure;
    private float _inPeak, _outPeak;
    private double _ms;
    private long _ticks = Environment.TickCount64, _renderTicks = Environment.TickCount64;
    public float Gain { get => Volatile.Read(ref _gain); set => Volatile.Write(ref _gain, Math.Clamp(value, 0, 2)); }
    public float Strength { get => Volatile.Read(ref _strength); set => Volatile.Write(ref _strength, Math.Clamp(value, 0, 1)); }

    public bool AutoLevel { get => Volatile.Read(ref _autoLevel); set => Volatile.Write(ref _autoLevel, value); }
    internal bool WaitingForReader { get { lock (_gate) return _onDemand && !_reading; } }

    public AudioPump(IFilter filter, float strength, float gain, bool autoLevel = false, DspMode mode = DspMode.Auto, bool onDemand = false)
        : this(filter, strength, gain, autoLevel, mode, onDemand, StandbyMs) { }

    private AudioPump(IFilter filter, float strength, float gain, bool autoLevel, DspMode mode, bool onDemand, int idleMs, Thread? owner = null)
    {
        _idleMs = idleMs;
        _filter = filter;
        _onDemand = onDemand;
        AutoLevel = autoLevel;
        Strength = Math.Clamp(strength, 0, 1);
        Gain = Math.Clamp(gain, 0, 2);
        int block = _blockSamples = filter.BlockSamples;
        // Capacity covers short scheduling stalls. It is not a startup delay.
        _capture = new SampleQueue(PlayoutBuffer.Capacity(block));
        _playback = new PlayoutBuffer(block, Dsp.Get(mode));
        _worker = owner ?? Worker(Work);
        if (owner == null) _worker.Start();
    }

    private static Thread Worker(ThreadStart run) => new(run) { Name = "SumiMic inference", IsBackground = true };

    // Allocate, warm up, run and reload on the same thread. Native allocators
    // can then reuse their per-thread pools after a long USB pause.
    internal static AudioPump Start(Func<IFilter> load, Action<IFilter> warmUp, DspMode mode, bool onDemand,
        int idleMs = StandbyMs)
    {
        var ready = new TaskCompletionSource<AudioPump>(TaskCreationOptions.RunContinuationsAsynchronously);
        Worker(() =>
        {
            try
            {
                using var filter = load();
                warmUp(filter);
                var pump = new AudioPump(filter, 1, 1, false, mode, onDemand, idleMs, Thread.CurrentThread);
                ready.SetResult(pump);
                pump.Work();
            }
            catch (Exception e) { ready.TrySetException(e); }
        }).Start();
        return ready.Task.GetAwaiter().GetResult();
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
            if (_onDemand)
            {
                // Keep capture health and the input meter live. Never enqueue
                // microphone data or wake the worker without a USB reader.
                if (_reading && _ticks - _renderTicks > ReaderTimeoutMs) PauseLocked();
                if (!_reading) return;
                if (_suspended)
                {
                    // On a slow cold start, keep the most recent input and
                    // leave half the queue free for the first inference.
                    int limit = (_capture.Count + _capture.Free) / 2;
                    if (input.Length > limit) input = input[^limit..];
                    int excess = _capture.Count + input.Length - limit;
                    if (excess > 0) _capture.Drop(excess);
                }
            }
            // A backlog must not become a delayed conversation. Never bypass
            // the model. A visible stop is preferable to passing raw speech.
            if (input.Length > _capture.Free)
            {
                Fail(new InvalidOperationException(_blockSamples switch
                {
                    1920 => "処理が追いつきません。VoxLock の「標準　80 ms」を試してください。",
                    3840 => "処理が追いつきません。VoxLock の「省CPU　160 ms」を試してください。",
                    _ => "負荷が高いため送信を停止しました。他のアプリを閉じて再開してください。"
                }));
                return;
            }
            // Wake once per complete inference block. Partial WASAPI packets
            // cannot be processed yet. Stop, reset and USB wake signal separately.
            bool incomplete = _capture.Count < _blockSamples;
            _capture.Write(input);
            if (incomplete && _capture.Count >= _blockSamples) Monitor.Pulse(_gate);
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
    // Keep the model warm through short pauses. Discard pre-call speech.
    internal void PullMono(Span<float> mono)
    {
        lock (_gate)
        {
            if (_stopped) { mono.Clear(); return; }
            long now = Environment.TickCount64;
            if (_onDemand && _reading && now - _renderTicks > ReaderTimeoutMs) PauseLocked();
            // Start loading immediately, while the first input block fills.
            if (!_reading && _onDemand) Monitor.Pulse(_gate);
            _reading = true;
            _renderTicks = now;
            _playback.ReadMono(mono);
        }
    }

    internal void PauseOutput()
    {
        lock (_gate) PauseLocked();
    }

    private void PauseLocked()
    {
        if (!_reading) return;
        _reading = false;
        _playback.Clear();
        if (!_onDemand) return;
        _capture.Clear();
        _outPeak = _correction = 0;
        _ms = 0;
        // Only the worker touches the filter. This flag also invalidates
        // an in-flight block if a new reader connects before it completes.
        _reset = true;
        Monitor.Pulse(_gate);
    }

    private void Work()
    {
        int n = _blockSamples;
        var x = new float[n];
        var y = new float[n];
        var idle = _onDemand ? _filter as IIdleFilter : null;
        try
        {
            while (true)
            {
                bool reset, suspend, resume;
                lock (_gate)
                {
                    while (true)
                    {
                        if (_stopped) return;
                        reset = _reset;
                        resume = !reset && _reading && _suspended;
                        suspend = false;
                        if (reset || resume || _capture.Count >= n) break;
                        if (idle != null && !_reading && !_suspended)
                        {
                            long wait = _idleMs - (Environment.TickCount64 - _renderTicks);
                            if (wait <= 0) { _suspended = suspend = true; break; }
                            Monitor.Wait(_gate, (int)wait);
                        }
                        else Monitor.Wait(_gate);
                    }
                    _reset = false;
                    if (!reset && !resume && !suspend) _capture.Read(x);
                }
                // Never load or release a model while holding the callback lock.
                // Recheck read state, cancellation and pending resets afterwards.
                if (suspend || resume)
                {
                    if (suspend) idle!.Suspend();
                    else
                    {
                        idle!.Resume();
                        lock (_gate) _suspended = false;
                    }
                    continue;
                }
                if (reset)
                {
                    Array.Clear(x);
                    Array.Clear(y);
                    if (_filter is IStreamReset state) state.Reset();
                    continue;
                }
                long start = Stopwatch.GetTimestamp();
                float peak = _filter.Process(x, y, Strength, Gain, AutoLevel);
                double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                lock (_gate)
                {
                    if (_stopped) break;
                    if (_onDemand && _reading && Environment.TickCount64 - _renderTicks > ReaderTimeoutMs)
                        PauseLocked();
                    if (_reset || (_onDemand && !_reading)) continue;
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
}
