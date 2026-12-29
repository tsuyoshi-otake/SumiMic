using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

[assembly: InternalsVisibleTo("SumiMic.Check")]
[assembly: InternalsVisibleTo("SumiMic.ViewCheck")]
[assembly: InternalsVisibleTo("SumiMic")]
namespace SumiMic.Core;

// Bind a complete, immutable kernel set once per supported SIMD width. The
// selected FFT and its coefficient layout always travel together. The module
// stays loaded for the lifetime of the process, including concurrent streams.
internal sealed unsafe class Dsp
{
    private static readonly Lazy<nint> Library = new(() => NativeLibrary.Load(Path.Combine(
        AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "sumidsp.dll" : "libsumidsp.so")));
    private static readonly Lazy<Dsp> Baseline = new(() => new(DspMode.Sse2, 4, ""));
    private static readonly Lazy<Dsp> Medium = new(() => new(DspMode.Avx2, 8, "_avx2"));
    private static readonly Lazy<Dsp> Wide = new(() => new(DspMode.Avx512, 16, "_avx512"));

    internal static Dsp Get(DspMode requested = DspMode.Auto)
    {
        DspMode mode = requested == DspMode.Auto ? DspSupport.Best : requested;
        if (!DspSupport.Supports(mode))
            throw new PlatformNotSupportedException("この CPU または OS で使用できない命令セットです。");
        return mode switch
        {
            DspMode.Avx512 => Wide.Value,
            DspMode.Avx2 => Medium.Value,
            DspMode.Sse2 => Baseline.Value,
            _ => throw new ArgumentOutOfRangeException(nameof(requested))
        };
    }

    internal readonly DspMode Mode;
    private readonly int _lanes;
    internal readonly float[] Factors;
    internal readonly delegate* unmanaged<float*, float*, int*, float*, void> Pack;
    internal readonly delegate* unmanaged<float*, int*, float*, void> Mirror;
    internal readonly delegate* unmanaged<float*, float*, float*, void> Fft;
    internal readonly delegate* unmanaged<float*, float*, float*, float*, void> DpdfOla, VoxOla;
    internal readonly delegate* unmanaged<float*, float*, float*, int, void> Down, Up;
    private readonly delegate* unmanaged<float*, float*, float*, int, float> _mix, _mix4;
    private readonly delegate* unmanaged<float*, float> _energy;
    private readonly delegate* unmanaged<float*, float*, float*, float> _ramp;
    private readonly delegate* unmanaged<float*, float*, int, void> _stereo;
    private readonly delegate* unmanaged<float*, float*, void> _scores;
    private static readonly float[] Ramp = Enumerable.Range(1, 480).Select(i => i / 480f).ToArray();

    private Dsp(DspMode mode, int lanes, string suffix)
    {
        nint Export(string name) => NativeLibrary.GetExport(Library.Value, name);
        Mode = mode;
        _lanes = lanes;
        Pack = (delegate* unmanaged<float*, float*, int*, float*, void>)Export("sm_pack");
        Mirror = (delegate* unmanaged<float*, int*, float*, void>)Export("sm_mirror");
        Fft = (delegate* unmanaged<float*, float*, float*, void>)Export("sm_fft960" + suffix);
        DpdfOla = (delegate* unmanaged<float*, float*, float*, float*, void>)Export("sm_dpdf_ola" + suffix);
        VoxOla = (delegate* unmanaged<float*, float*, float*, float*, void>)Export("sm_vox_ola" + suffix);
        Down = (delegate* unmanaged<float*, float*, float*, int, void>)Export("sm_down3" + suffix);
        Up = (delegate* unmanaged<float*, float*, float*, int, void>)Export("sm_up3" + suffix);
        _mix = (delegate* unmanaged<float*, float*, float*, int, float>)Export("sm_mix" + suffix);
        _mix4 = (delegate* unmanaged<float*, float*, float*, int, float>)Export("sm_mix");
        _energy = (delegate* unmanaged<float*, float>)Export("sm_energy480" + suffix);
        _ramp = (delegate* unmanaged<float*, float*, float*, float>)Export("sm_ramp480" + suffix);
        _stereo = (delegate* unmanaged<float*, float*, int, void>)Export("sm_stereo" + suffix);
        _scores = (delegate* unmanaged<float*, float*, void>)Export("sm_scores" + suffix);
        Factors = Stft.BuildFactors(lanes / 2);
    }

    internal void Stereo(ReadOnlySpan<float> mono, Span<float> pairs)
    {
        if (pairs.Length / 2 < mono.Length) throw new ArgumentException();
        int n = mono.Length & -_lanes;
        if (n > 0)
            fixed (float* x = mono, y = pairs) _stereo(x, y, n);
        for (int i = n; i < mono.Length; ++i) pairs[i*2] = pairs[i*2+1] = mono[i];
    }

    internal void ScoreLags(ReadOnlySpan<float> window, Span<float> scores)
    {
        if (window.Length != 720 || scores.Length != 432) throw new ArgumentException();
        fixed (float* x = window, e = scores) _scores(x, e);
    }

    internal float Energy480(ReadOnlySpan<float> frame)
    {
        if (frame.Length != 480) throw new ArgumentException();
        fixed (float* p = frame) return _energy(p);
    }

    internal float Ramp480(Span<float> frame, float start, float end)
    {
        if (frame.Length != 480) throw new ArgumentException();
        float* gains = stackalloc float[] { start, end - start };
        fixed (float* p = frame, r = Ramp) return _ramp(p, r, gains);
    }

    public float Mix(Span<float> wet, ReadOnlySpan<float> dry, float wetGain, float dryGain, float limit = .985f)
    {
        if (dry.Length < wet.Length || wet.Length % 4 != 0) throw new ArgumentException("Invalid mix buffer");
        if (wet.IsEmpty) return 0;
        float* gains = stackalloc float[] { wetGain, dryGain, limit };
        var mix = wet.Length % _lanes == 0 ? _mix : _mix4;
        fixed (float* w = wet, d = dry) return mix(w, d, gains, wet.Length);
    }
}

// Plan tables are built once, shared read-only. Every stream owns its scratch
// buffers, overlap history and ONNX state.
internal sealed unsafe class Stft(Dsp dsp)
{
    internal const int Size = 960, Hop = 480;
    private static readonly int[] Radices = [2, 2, 2, 2, 2, 2, 3, 5];
    private static readonly int[] Reverse = new int[Size];
    private static readonly float[] Window = new float[Size], Synthesis = new float[Size];
    private readonly float[] _complex = new float[Size * 2], _scratch = new float[Size * 2], _tail = new float[Hop];

    static Stft()
    {
        for (int i = 0; i < Size; i++)
        {
            double t = Math.Sin(Math.PI * (i + .5) / Size);
            Window[i] = (float)Math.Sin(.5 * Math.PI * t * t);
            Synthesis[i] = Window[i] / Size;
            int x = i, n = Size;
            foreach (int r in Radices)
            {
                n /= r;
                Reverse[i] += x % r * n;
                x /= r;
            }
        }
    }

    // Two floats per complex value. For small stages the vector must not
    // span a group boundary, matching the stage widths in wide.inc.
    internal static float[] BuildFactors(int complexWidth)
    {
        var table = new List<float>();
        int m = 1;
        foreach (int r in Radices)
        {
            int width = Math.Min(m, complexWidth);
            if (m > 1)
            {
                for (int k = 0; k < r * m; k += width)
                    for (int p = 1; p < r; p++)
                    {
                        double d = -2 * Math.PI * p / (m * r);
                        int start = table.Count;
                        for (int i = 0; i < width * 4; i++) table.Add(0);
                        for (int i = 0; i < width; i++)
                        {
                            var (sin, cos) = MathF.SinCos((float)(d * (k + i)));
                            int pos = start + 2 * i;
                            table[pos] = table[pos + 1] = cos;
                            table[pos + 2 * width] = -sin;
                            table[pos + 2 * width + 1] = sin;
                        }
                    }
            }
            m *= r;
        }
        return table.ToArray();
    }

    public void Analyze(ReadOnlySpan<float> input, Span<float> spectrum)
    {
        if (input.Length != Size || spectrum.Length != Size + 2) throw new ArgumentException();
        fixed (float* x = input, w = Window, z = _complex, tmp = _scratch, t = dsp.Factors)
        fixed (int* p = Reverse)
        {
            dsp.Pack(x, w, p, z);
            dsp.Fft(z, tmp, t);
        }
        _complex.AsSpan(0, Size + 2).CopyTo(spectrum);
    }

    public void Synthesize(ReadOnlySpan<float> spectrum, Span<float> output)
    {
        if (output.Length != Hop || spectrum.Length != Size + 2) throw new ArgumentException();
        fixed (float* s = spectrum, w = Synthesis, z = _complex, tmp = _scratch, t = dsp.Factors, tail = _tail, dst = output)
        fixed (int* p = Reverse)
        {
            dsp.Mirror(s, p, z);
            dsp.Fft(z, tmp, t);
            dsp.DpdfOla(z, w, tail, dst);
        }
    }
}

internal sealed unsafe class Converter3(int maxBlock48, Dsp dsp)
{
    private static readonly float[] Low = new float[96], High = new float[96];
    internal static ReadOnlySpan<float> LowPass => Low;
    private readonly float[] _history = new float[maxBlock48 + 95];

    static Converter3()
    {
        // Symmetric 96-tap Blackman lowpass. The reverse chronological
        // coefficients below are stored in input order for forward loads.
        double sum = 0;
        for (int i = 0; i < 96; i++)
        {
            double x = Math.PI * (i - 47.5), a = 2 * Math.PI * i / 95;
            Low[i] = (float)(Math.Sin(x * (2 * 7000.0 / 48000)) / x *
                             (.42 - .5 * Math.Cos(a) + .08 * Math.Cos(2 * a)));
            sum += Low[i];
        }
        for (int i = 0; i < 96; i++) Low[i] /= (float)sum;
        for (int phase = 0; phase < 3; phase++)
            for (int i = 0; i < 32; i++)
                High[phase * 32 + i] = 3 * Low[(31 - i) * 3 + phase];
    }

    public void Down(ReadOnlySpan<float> x, Span<float> y)
    {
        if (x.Length != y.Length * 3 || x.Length + 95 > _history.Length) throw new ArgumentException();
        x.CopyTo(_history.AsSpan(95));
        fixed (float* a = _history, b = y, h = Low) dsp.Down(a, b, h, y.Length);
        _history.AsSpan(x.Length, 95).CopyTo(_history);
    }

    public void Up(ReadOnlySpan<float> x, Span<float> y)
    {
        if (x.Length * 3 != y.Length || x.Length + 31 > _history.Length) throw new ArgumentException();
        x.CopyTo(_history.AsSpan(31));
        fixed (float* a = _history, b = y, h = High) dsp.Up(a, b, h, x.Length);
        _history.AsSpan(x.Length, 31).CopyTo(_history);
    }
}
