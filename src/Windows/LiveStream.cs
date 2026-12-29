using SumiMic.Core;

namespace SumiMic;

// One control per send. The UI only publishes requests and invalidates old
// buffers. The audio thread owns model loading, WASAPI and pump disposal.
internal sealed class LiveStream : IDisposable
{
    private readonly object _gate = new();
    private readonly AutoResetEvent _changed = new(false);
    private volatile AudioPump? _pump;
    private volatile Request _current = null!;
    internal Request Current => _current;

    internal void Change(Request next)
    {
        lock (_gate)
        {
            // No queued raw speech may follow a request to enable isolation.
            _pump?.Silence();
            _pump = null;
            _current = next;
            _changed.Set();
        }
    }

    internal bool Attach(Request owner, AudioPump pump)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(owner, _current)) return false;
            _pump = pump;
            _changed.Reset();
            return true;
        }
    }

    internal void Detach()
    {
        lock (_gate)
        {
            _pump?.Silence();
            _pump = null;
        }
    }

    internal WaitHandle Changed => _changed;
    internal void Push(ReadOnlySpan<float> input) => _pump?.Push(input);
    internal void PullStereo(Span<float> output)
    {
        if (_pump is { } pump) pump.PullStereo(output);
        else output.Clear();
    }

    public void Dispose()
    {
        Detach();
        _changed.Dispose();
    }
}
