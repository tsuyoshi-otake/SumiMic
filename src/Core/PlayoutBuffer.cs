namespace SumiMic.Core;

// Render and capture are independent clocks. Keep the ordinary path sample
// exact. For sustained skew, join similar waveforms rather than throwing
// away an entire model block or changing the pitch of every sample.
internal sealed class PlayoutBuffer(int block, Dsp dsp)
{
    private const int Ms = 48;
    private readonly int _interval = Math.Max(160 * Ms, block * 2);
    private const int Fade = 3 * Ms, MaxShift = 12 * Ms;
    private readonly SampleQueue _queue = new(Capacity(block));
    private readonly int _initial = Math.Max(20 * Ms, block / 2);
    private int _extra, _held, _elapsed, _stable, _sinceWrite;
    private long _area;
    private bool _playing;
    private int _adjust;
    public int Count => _queue.Count;
    public int Underruns { get; private set; }
    public int Overruns { get; private set; }
    public int Gaps => Underruns + Overruns;
    internal long Shortened { get; private set; }
    internal long Extended { get; private set; }

    internal static int Capacity(int blockSize) => Math.Clamp(4 * blockSize, 200 * Ms, 480 * Ms);

    public void Clear()
    {
        _queue.Clear();
        _playing = false;
        _extra = _held = _elapsed = _stable = _sinceWrite = _adjust = 0;
        _area = 0;
    }

    public void Write(ReadOnlySpan<float> samples)
    {
        // Detect a late packet even when the queue absorbed the stall.
        // Keep a little more headroom on a jittery device, up to 40 ms.
        if (_playing && _sinceWrite > block + 20 * Ms)
        {
            _extra = Math.Max(_extra, Math.Min(_sinceWrite - block, 40 * Ms));
            _stable = _adjust = 0;
        }
        _sinceWrite = 0;
        if (samples.Length > _queue.Free)
        {
            // Even if the render device stalls completely, keep the newest
            // filtered samples, count the discontinuity and bound latency.
            _queue.Drop(samples.Length - _queue.Free);
            Overruns++;
        }
        _queue.Write(samples);
        // Do the bounded search on the worker, once a fresh packet is in.
        // A low-water correction needs more audio than was left after a read.
        if (_adjust != 0 && Count >= Fade + MaxShift)
        {
            int reserve = _initial + _extra;
            if (_adjust > 0 && Count >= reserve + MaxShift) Align(shorten: true);
            if (_adjust < 0 && Count < reserve + block && _queue.Free >= MaxShift) Align(shorten: false);
            _adjust = 0;
        }
    }

    public void ReadStereo(Span<float> pairs) => Read(pairs, true);
    public void ReadMono(Span<float> mono) => Read(mono, false);

    private void Read(Span<float> pairs, bool stereo)
    {
        int channels = stereo ? 2 : 1;
        int frames = pairs.Length / channels;
        if (frames == 0) { pairs.Clear(); return; }
        int reserve = _initial + _extra;
        if (!_playing)
        {
            // Count render periods after the first packet. In particular a
            // 40 ms reserve need not wait for a second 80 ms model packet.
            bool ready = Count >= block + reserve || (block > reserve && _held >= reserve);
            if (Count < frames || !ready)
            {
                if (Count > 0) _held += frames;
                pairs.Clear();
                return;
            }
            _playing = true;
        }

        int n = Math.Min(Count, frames);
        // Integrate the midpoint depth over at least two model periods. Comparing
        // one instantaneous reading would chase the model's natural bursts.
        _area += (long)(Count - n / 2) * n;
        _elapsed += n;
        _stable += n;
        _sinceWrite += n;
        if (stereo) _queue.Stereo(pairs[..(2 * n)], dsp);
        else _queue.Read(pairs[..n]);
        pairs[(channels * n)..].Clear();
        if (n < frames)
        {
            Underruns++;
            _playing = false;
            _extra = Math.Min(_extra + 20 * Ms, 40 * Ms);
            _stable = _held = _elapsed = _adjust = 0;
            _area = 0;
            return;
        }
        if (_stable >= 5000 * Ms)
        {
            _extra = Math.Max(0, _extra - 10 * Ms);
            _stable = 0;
        }
        if (_elapsed < _interval) return;
        long error = _area / _elapsed - (reserve + block / 2);
        _adjust = error > 15 * Ms ? 1 : error < -10 * Ms ? -1 : 0;
        _elapsed = 0;
        _area = 0;
    }

    private void Align(bool shorten)
    {
        Span<float> x = stackalloc float[Fade + MaxShift];
        _queue.Peek(x);
        // Test every lag from 3 to just under 12 ms. Start with the shortest
        // match on silence and on signals with several equivalent periods.
        Span<float> scores = stackalloc float[MaxShift - Fade];
        dsp.ScoreLags(x, scores);
        int best = 0;
        for (int i = 1; i < scores.Length; ++i)
            if (scores[i] < scores[best]) best = i;
        best += Fade;

        int from = shorten ? 0 : best, to = shorten ? best : 0;
        for (int i = 0; i < Fade; ++i)
        {
            float mix = (float)i / (Fade - 1);
            x[from + i] += mix * (x[to + i] - x[from + i]);
        }
        _queue.Drop(to + Fade);
        _queue.Prepend(x[..(from + Fade)]);
        if (shorten) Shortened += best;
        else Extended += best;
    }
}
