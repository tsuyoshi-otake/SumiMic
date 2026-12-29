namespace SumiMic.Core;

// Optional, after VoxLock and before AGC. A pitch mismatch alone is not
// evidence of a second speaker. Also require sustained periodicity and
// energy rejected by the model. Never route microphone audio to the output.
internal sealed class VoiceOverlap
{
    private const int Hop = 480, Delay = VoxStream.Tail * 3 + Converter3.RoundTripDelay;
    private const int Step = 40, Window = 160; // 10 and 40 ms at 4 kHz
    private readonly float[] _history, _periods = new float[Window];
    private readonly float _low, _high;
    private float _inputPower, _rejectedPower, _voiced, _outside, _reduction;

    internal VoiceOverlap(ReadOnlySpan<float> sample, int block)
    {
        if (sample.Length != 48000 || block <= 0 || block % Hop != 0) throw new ArgumentException();
        _history = new float[Delay + block];
        // Robust central range of voiced periods from this enrollment.
        // Ignore silence and unvoiced consonants. No demographic thresholds.
        Span<int> periods = stackalloc int[300];
        int count = 0;
        for (int i = 0; i < sample.Length; i += 160)
        {
            int period = Measure(sample.Slice(i, 160), out float confidence);
            if (confidence > .7f) periods[count++] = period;
        }
        Array.Clear(_periods);
        if (count < 30) return;
        periods[..count].Sort();
        _low = periods[(count - 1) / 10];
        _high = periods[count - 1 - (count - 1) / 10];
    }

    // Stage before interpolation to support in-place preview. Keep only
    // the model and resampler delay between calls.
    internal void Capture(ReadOnlySpan<float> input)
    {
        if (input.Length + Delay != _history.Length) throw new ArgumentException();
        input.CopyTo(_history.AsSpan(Delay));
    }

    internal void Apply(Span<float> isolated)
    {
        if (isolated.Length + Delay != _history.Length) throw new ArgumentException();
        if (_high > 0)
            for (int i = 0; i < isolated.Length; i += Hop)
                ProcessHop(_history.AsSpan(i, Hop), isolated.Slice(i, Hop));
        _history.AsSpan(isolated.Length).CopyTo(_history);
        _history.AsSpan(Delay).Clear();
    }

    private static float Unit(float v) => Math.Clamp(v, 0, 1);

    private void ProcessHop(ReadOnlySpan<float> mic, Span<float> voice)
    {
        float input = 0, rejected = 0;
        // Compare the same low band on both paths. A wideband mic can
        // have considerable energy outside VoxLock's 16 kHz sample rate.
        for (int i = 0; i < Hop; i += 6)
        {
            float x = 0, y = 0;
            for (int j = 0; j < 6; j++)
            {
                x += mic[i+j];
                y += voice[i+j];
            }
            float r = x - y / 1.05f;
            input += x * x;
            rejected += r * r;
        }
        _inputPower += .02f * (input - _inputPower);
        _rejectedPower += .02f * (rejected - _rejectedPower);
        float competing = Unit((_rejectedPower / (_inputPower + .0006f) - .012f) * 20);

        int period = Measure(voice, out float confidence);
        float distance = Math.Max(_low / period, period / _high);
        bool voiced = confidence > .6f;
        _voiced += .12f * ((voiced ? 1 : 0) - _voiced);
        _outside += .12f * ((voiced && distance > 1.15f ? 1 : 0) - _outside);
        float sustained = Unit((_outside / (_voiced + .02f) - .6f) * 3) * Unit((_voiced - .28f) * 3);
        float mismatch = Unit((distance - 1.09f) / .22f) * Unit((confidence - .58f) / .21f);

        // Bound extra reduction to 6.75 dB, with no added lookahead.
        float desired = .54f * competing * sustained * mismatch;
        if (desired == 0 && _reduction == 0) return;
        float next = _reduction + .55f * (desired - _reduction);
        if (next < 1e-6f) next = 0;
        for (int i = 0; i < Hop; i++)
            voice[i] *= 1 - (_reduction + (next - _reduction) * ((i + 1f) / Hop));
        _reduction = next;
    }

    // Normalized autocorrelation over the latest 40 ms. Pick the first
    // local peak near the best score to avoid tracking subharmonics.
    private int Measure(ReadOnlySpan<float> frame, out float confidence)
    {
        _periods.AsSpan(Step).CopyTo(_periods);
        int stride = frame.Length / Step;
        for (int i = 0; i < Step; i++)
        {
            float sum = 0;
            for (int j = 0; j < stride; j++) sum += frame[i * stride + j];
            _periods[Window - Step + i] = sum / stride;
        }
        float mean = 0;
        foreach (float x in _periods) mean += x;
        mean /= Window;
        Span<float> centered = stackalloc float[Window];
        for (int i = 0; i < Window; i++) centered[i] = _periods[i] - mean;
        Span<float> correlation = stackalloc float[60];
        float best = 0;
        for (int lag = 7; lag <= 59; lag++)
        {
            float cross = 0, energy = 0;
            for (int i = lag; i < Window; i++)
            {
                float x = centered[i], y = centered[i - lag];
                cross += x * y;
                energy += x * x + y * y;
            }
            correlation[lag] = 2 * cross / (energy + 1e-9f);
            if (lag >= 9 && correlation[lag-1] > correlation[lag] && correlation[lag-1] >= correlation[lag-2])
                best = Math.Max(best, correlation[lag-1]);
        }
        if (best > 0)
            for (int lag = 8; lag <= 58; lag++)
                if (correlation[lag] >= .88f * best && correlation[lag] > correlation[lag+1] &&
                    correlation[lag] >= correlation[lag-1])
                {
                    confidence = correlation[lag];
                    return lag;
                }
        confidence = 0;
        return 1;
    }

    internal void Clear()
    {
        Array.Clear(_history);
        Array.Clear(_periods);
        _inputPower = _rejectedPower = _voiced = _outside = _reduction = 0;
    }
}
