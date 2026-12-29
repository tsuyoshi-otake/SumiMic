namespace SumiMic.Core;

// Single-channel ring. The audio pump serializes reads and writes.
internal sealed class SampleQueue(int capacity)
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
    public void Prepend(ReadOnlySpan<float> x)
    {
        _read = (_read + _buf.Length - x.Length) % _buf.Length;
        int n = Math.Min(x.Length, _buf.Length - _read);
        x[..n].CopyTo(_buf.AsSpan(_read));
        x[n..].CopyTo(_buf);
        Count += x.Length;
    }
    public void Read(Span<float> y)
    {
        Peek(y);
        Drop(y.Length);
    }
    public void Peek(Span<float> y)
    {
        int n = Math.Min(y.Length, _buf.Length - _read);
        _buf.AsSpan(_read, n).CopyTo(y);
        _buf.AsSpan(0, y.Length - n).CopyTo(y[n..]);
    }
    public void Drop(int n)
    {
        Count -= n;
        _read = (_read + n) % _buf.Length;
    }
    public void Stereo(Span<float> pairs, Dsp dsp)
    {
        int frames = pairs.Length / 2;
        int first = Math.Min(frames, _buf.Length - _read);
        dsp.Stereo(_buf.AsSpan(_read, first), pairs);
        if (first < frames) dsp.Stereo(_buf.AsSpan(0, frames - first), pairs[(2 * first)..]);
        Drop(frames);
    }
}
