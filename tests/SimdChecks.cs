using System.Diagnostics;
using System.Runtime.InteropServices;
using SumiMic.Core;

static class SimdChecks
{
    public static readonly DspMode[] Modes = Enum.GetValues<DspMode>()
        .Where(m => m != DspMode.Auto && DspSupport.Supports(m)).ToArray();

    public static void Equal(float[] expected, float[] actual, string label)
    {
        var a = MemoryMarshal.Cast<float,int>(expected.AsSpan());
        var b = MemoryMarshal.Cast<float,int>(actual.AsSpan());
        if (a.SequenceEqual(b)) return;
        int i = 0;
        while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
        throw new Exception($"{label} differs at float {i}");
    }

    public static void Verify(float[] signal)
    {
        Console.WriteLine($"Auto DSP: {Dsp.Get().Mode}. Available: {string.Join(", ", Modes)}");
        if (Dsp.Get().Mode != Modes[^1]) throw new Exception("auto dispatch");
        foreach (DspMode mode in Enum.GetValues<DspMode>().Append((DspMode)999))
            if (!DspSupport.Supports(mode))
            {
                try { Dsp.Get(mode); throw new Exception("accepted unavailable mode"); }
                catch (PlatformNotSupportedException) { }
            }
        var baseline = Dsp.Get(DspMode.Sse2);
        foreach (var mode in Modes)
        {
            var dsp = Dsp.Get(mode);
            if (dsp.Mode != mode) throw new Exception("manual dispatch");
            CheckRender(dsp, signal);
            var st0 = new Stft(baseline);
            var st1 = new Stft(dsp);
            var a = new float[962];
            var b = new float[962];
            var x = new float[480];
            var y = new float[480];
            for (int j = 1; j + 960 <= signal.Length; j += 480)
            {
                st0.Analyze(signal.AsSpan(j, 960), a);
                st1.Analyze(signal.AsSpan(j, 960), b);
                Equal(a, b, $"{mode} spectrum");
                st0.Synthesize(a, x);
                st1.Synthesize(b, y);
                Equal(x, y, $"{mode} synthesis");
            }
            var down0 = new Converter3(3840, baseline);
            var down1 = new Converter3(3840, dsp);
            var up0 = new Converter3(3840, baseline);
            var up1 = new Converter3(3840, dsp);
            foreach (int n in new[] { 0, 1, 3, 7, 16, 17, 159, 160, 640, 1280, 5 })
            {
                float[] l0 = new float[n+2], l1 = new float[n+2];
                float[] h0 = new float[3*n+2], h1 = new float[3*n+2];
                down0.Down(signal.AsSpan(1,3*n), l0.AsSpan(1,n));
                down1.Down(signal.AsSpan(1,3*n), l1.AsSpan(1,n));
                Equal(l0, l1, $"{mode} decimate {n}");
                up0.Up(l0.AsSpan(1,n), h0.AsSpan(1,3*n));
                up1.Up(l1.AsSpan(1,n), h1.AsSpan(1,3*n));
                Equal(h0, h1, $"{mode} interpolate {n}");
            }
            foreach (int n in new[] { 0, 4, 8, 12, 16, 20, 32, 480, 1920, 3840 })
            {
                float[] w = signal[..(n+2)];
                if (n >= 4) { w[1] = float.NaN; w[2] = 3; w[3] = -1.5f; w[n] = float.NegativeInfinity; }
                float[] v = (float[])w.Clone();
                var dry = signal.AsSpan(17, n);
                float left = baseline.Mix(w.AsSpan(1,n), dry, .83f, .34f);
                float right = dsp.Mix(v.AsSpan(1,n), dry, .83f, .34f);
                Equal(w, v, $"{mode} unaligned mix {n}");
                if (left != right) throw new Exception($"{mode} peak {n}");
            }
            // Exercise peak reduction for all possible lanes without clipping.
            for (int i = 0; i < 16; i++)
            {
                var buf = new float[32];
                buf[16 + i] = (i % 2 == 0) ? .61f : -.61f;
                if (dsp.Mix(buf, signal, 1, 0) != .61f) throw new Exception($"{mode} peak lane {i}");
            }
            CheckVoiceOverlap(baseline, dsp, signal);
            Console.WriteLine($"{mode} FFT, both overlaps, FIR, mix and peaks match SSE2 bit-for-bit");
        }
    }

    private static unsafe void CheckVoiceOverlap(Dsp baseline, Dsp dsp, float[] input)
    {
        float[] tail0 = new float[384], tail1 = new float[384];
        float[] y0 = new float[130], y1 = new float[130];
        fixed (float* x = input, o = tail0, p = tail1, y = y0, z = y1)
            for (int j = 1; j + 512 < input.Length; j += 512)
            {
                baseline.VoxOla(x + j, o, y + 1, x + 7);
                dsp.VoxOla(x + j, p, z + 1, x + 7);
                Equal(y0, y1, $"{dsp.Mode} VoxLock hop");
                Equal(tail0, tail1, $"{dsp.Mode} VoxLock overlap");
            }
    }

    // Rotate the order every round, using identical inputs and preallocated buffers.
    private static void CheckRender(Dsp dsp, float[] signal)
    {
        float[] dst = new float[2*1441+2];
        foreach (int n in new[] {0,1,3,4,7,8,13,16,31,32,33,479,480,481,1441})
        {
            Array.Fill(dst, 42);
            dsp.Stereo(signal.AsSpan(3,n), dst.AsSpan(1,n*2));
            if (dst[0] != 42 || dst[2*n+1] != 42) throw new Exception("stereo boundary");
            for (int j = 0; j < n; ++j)
                if (dst[1+2*j] != signal[3+j] || dst[2+2*j] != signal[3+j]) throw new Exception("stereo");
        }
        var scores = new float[434];
        for (int offset = 1; offset < 18; ++offset)
        {
            var x = signal.AsSpan(offset, 720);
            dsp.ScoreLags(x, scores.AsSpan(1,432));
            if (scores[0] != 0 || scores[^1] != 0) throw new Exception("lag boundary");
            for (int lag = 144; lag < 576; ++lag)
            {
                float sum = 0;
                for (int i = 0; i < 144; ++i)
                {
                    float d = x[i] - x[lag+i];
                    sum += d*d;
                }
                if (scores[lag - 143] != sum) throw new Exception("lag " + lag);
            }
        }
        Console.WriteLine($"{dsp.Mode} stereo tails, ring segments and 432 alignment scores match scalar");
    }

    public static void Benchmark(float[] signal)
    {
        var cases = Modes.Select(mode => new Timings(signal, Dsp.Get(mode))).ToArray();
        foreach (var c in cases) c.Measure(-1);
        for (int round = 0; round < 9; round++)
            for (int i = 0; i < cases.Length; i++)
                cases[(i + round) % cases.Length].Measure(round);
        foreach (var c in cases) c.Print();
    }

    private sealed class Timings(float[] signal, Dsp dsp)
    {
        readonly Stft _stft = new(dsp);
        readonly Converter3 _down = new(1920, dsp), _up = new(1920, dsp);
        readonly float[] _spec = new float[962], _pcm = new float[480];
        readonly float[] _lo = new float[640], _hi = new float[1920];
        readonly float[] _scores = new float[432], _pairs = new float[960];
        readonly double[] _scoreUs = new double[9], _pairUs = new double[9];
        readonly double[] _fftUs = new double[9], _downUs = new double[9], _upUs = new double[9];
        public void Measure(int round)
        {
            int n = round == -1 ? 300 : 1400;
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < n; i++)
            {
                _stft.Analyze(signal.AsSpan(0,960), _spec);
                _stft.Synthesize(_spec, _pcm);
            }
            if (round >= 0) _fftUs[round] = Stopwatch.GetElapsedTime(start).TotalMicroseconds / n;
            start = Stopwatch.GetTimestamp();
            for (int i = 0; i < n; i++) _down.Down(signal.AsSpan(0,1920), _lo);
            if (round >= 0) _downUs[round] = Stopwatch.GetElapsedTime(start).TotalMicroseconds / n;
            start = Stopwatch.GetTimestamp();
            for (int i = 0; i < n; i++) _up.Up(_lo, _hi);
            if (round >= 0) _upUs[round] = Stopwatch.GetElapsedTime(start).TotalMicroseconds / n;
            start = Stopwatch.GetTimestamp();
            for (int i = 0; i < n*8; ++i) dsp.Stereo(_pcm, _pairs);
            if (round >= 0) _pairUs[round] = Stopwatch.GetElapsedTime(start).TotalMicroseconds / (8*n);
            start = Stopwatch.GetTimestamp();
            for (int i = 0; i < n/4; ++i) dsp.ScoreLags(signal.AsSpan(0,720), _scores);
            if (round >= 0) _scoreUs[round] = Stopwatch.GetElapsedTime(start).TotalMicroseconds / (n/4);
        }
        public void Print() => Console.WriteLine(
            $"{dsp.Mode} median us: STFT/10ms {_fftUs.Order().ElementAt(4):F2}, " +
            $"down/40ms {_downUs.Order().ElementAt(4):F2}, up/40ms {_upUs.Order().ElementAt(4):F2}, " +
            $"stereo/10ms {_pairUs.Order().ElementAt(4):F3}, align {_scoreUs.Order().ElementAt(4):F2}");
    }
}
