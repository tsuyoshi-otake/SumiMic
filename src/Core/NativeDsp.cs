using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

[assembly: InternalsVisibleTo("SumiMic.Check")]
namespace SumiMic.Core;

// Fixed-size native interfaces stay internal. Validate spans before entering
// these functions, which deliberately do not allocate or check array bounds.
internal static unsafe class Dsp
{
    private const string Lib = "sumidsp";
    [DllImport(Lib, ExactSpelling = true)] internal static extern void sm_pack(float* frame, float* window, int* rev, float* z);
    [DllImport(Lib, ExactSpelling = true)] internal static extern void sm_mirror(float* spec, int* rev, float* z);
    [DllImport(Lib, ExactSpelling = true)] internal static extern void sm_fft960(float* z, float* work, float* factors);
    [DllImport(Lib, ExactSpelling = true)] internal static extern void sm_dpdf_ola(float* z, float* win, float* tail, float* output);
    [DllImport(Lib, ExactSpelling = true)] internal static extern void sm_vox_ola(float* frame, float* tail, float* output, float* gain);
    [DllImport(Lib, ExactSpelling = true)] internal static extern void sm_down3(float* samples, float* output, float* taps, int count);
    [DllImport(Lib, ExactSpelling = true)] internal static extern void sm_up3(float* samples, float* output, float* taps, int count);
    [DllImport(Lib, ExactSpelling = true)] private static extern float sm_mix(float* wet, float* dry, float* gains, int count);

    public static float Mix(Span<float> wet, ReadOnlySpan<float> dry, float wetGain, float dryGain)
    {
        if (dry.Length < wet.Length || wet.Length % 4 != 0) throw new ArgumentException("Invalid mix buffer");
        float* gains = stackalloc float[] { wetGain, dryGain, .985f };
        fixed (float* w = wet, d = dry) return sm_mix(w, d, gains, wet.Length);
    }
}

// Plan tables are built once, shared read-only. Every stream owns its scratch
// buffers, overlap history and ONNX state.
internal sealed unsafe class Stft
{
    internal const int Size = 960, Hop = 480;
    private static readonly int[] Radices = [2, 2, 2, 2, 2, 2, 3, 5];
    private static readonly int[] Reverse = new int[Size];
    private static readonly float[] Window = new float[Size], Synthesis = new float[Size];
    private static readonly float[] Factors;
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
        var table = new List<float>();
        int m = 1;
        foreach (int r in Radices)
        {
            if (m > 1)
            {
                for (int k = 0; k < r * m; k += 2)
                    for (int p = 1; p < r; p++)
                    {
                        double d = -2 * Math.PI * p / (m * r);
                        var (a, b) = MathF.SinCos((float)(d * k));
                        var (c, e) = MathF.SinCos((float)(d * (k + 1)));
                        table.AddRange([b, b, e, e, -a, a, -c, c]);
                    }
            }
            m *= r;
        }
        Factors = table.ToArray();
    }

    public void Analyze(ReadOnlySpan<float> input, Span<float> spectrum)
    {
        if (input.Length != Size || spectrum.Length != Size + 2) throw new ArgumentException();
        fixed (float* x = input, w = Window, z = _complex, tmp = _scratch, t = Factors)
        fixed (int* p = Reverse)
        {
            Dsp.sm_pack(x, w, p, z);
            Dsp.sm_fft960(z, tmp, t);
        }
        _complex.AsSpan(0, Size + 2).CopyTo(spectrum);
    }

    public void Synthesize(ReadOnlySpan<float> spectrum, Span<float> output)
    {
        if (output.Length != Hop || spectrum.Length != Size + 2) throw new ArgumentException();
        fixed (float* s = spectrum, w = Synthesis, z = _complex, tmp = _scratch, t = Factors, tail = _tail, dst = output)
        fixed (int* p = Reverse)
        {
            Dsp.sm_mirror(s, p, z);
            Dsp.sm_fft960(z, tmp, t);
            Dsp.sm_dpdf_ola(z, w, tail, dst);
        }
    }
}

internal sealed unsafe class Converter3
{
    private static readonly float[] Low = new float[96], High = new float[96];
    internal static ReadOnlySpan<float> LowPass => Low;
    private readonly float[] _history;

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

    public Converter3(int maxBlock48) => _history = new float[maxBlock48 + 95];

    public void Down(ReadOnlySpan<float> x, Span<float> y)
    {
        if (x.Length != y.Length * 3 || x.Length + 95 > _history.Length) throw new ArgumentException();
        x.CopyTo(_history.AsSpan(95));
        fixed (float* a = _history, b = y, h = Low) Dsp.sm_down3(a, b, h, y.Length);
        _history.AsSpan(x.Length, 95).CopyTo(_history);
    }

    public void Up(ReadOnlySpan<float> x, Span<float> y)
    {
        if (x.Length * 3 != y.Length || x.Length + 31 > _history.Length) throw new ArgumentException();
        x.CopyTo(_history.AsSpan(31));
        fixed (float* a = _history, b = y, h = High) Dsp.sm_up3(a, b, h, x.Length);
        _history.AsSpan(x.Length, 31).CopyTo(_history);
    }
}
