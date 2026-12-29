using System.Globalization;
using Microsoft.ML.OnnxRuntime;

namespace SumiMic.Core;

public interface IFilter : IDisposable
{
    int BlockSamples { get; }
    float CorrectionDb { get; }
    // 48 kHz, mono, normalized float. Both buffers must have BlockSamples values.
    float Process(ReadOnlySpan<float> input, Span<float> output, float strength, float gain, bool autoLevel = false);
}

internal sealed class Network : IDisposable
{
    private readonly InferenceSession _session;
    private readonly RunOptions _run;
    private readonly List<OrtValue> _memory = [];
    private readonly List<OrtIoBinding> _bindings = [];
    public IReadOnlyDictionary<string, string> Metadata => _session.ModelMetadata.CustomMetadataMap;
    public Network(string path, int threads)
    {
        using var opt = new SessionOptions
        {
            InterOpNumThreads = 1, IntraOpNumThreads = threads,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL
        };
        opt.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        _session = new InferenceSession(path, opt);
        _run = new RunOptions();
    }

    public OrtValue Bind(float[] data, params long[] dims)
    {
        var tensor = OrtValue.CreateTensorValueFromMemory(data, dims);
        _memory.Add(tensor);
        return tensor;
    }

    public OrtValue Zeros(params long[] dims) =>
        Bind(new float[checked((int)dims.Aggregate(1L, (m, n) => m * n))], dims);

    // ORT's collection-based Run marshals the names and handles on every call.
    // All buffers are CPU tensors. Bind each state direction once so the hot
    // path only dispatches a native run and observes the same backing arrays.
    public OrtIoBinding Prepare(string[] inputs, OrtValue[] values, string[] outputs, OrtValue[] results)
    {
        var binding = _session.CreateIoBinding();
        _bindings.Add(binding);
        for (int i = 0; i < inputs.Length; i++) binding.BindInput(inputs[i], values[i]);
        for (int i = 0; i < outputs.Length; i++) binding.BindOutput(outputs[i], results[i]);
        return binding;
    }

    public void Run(OrtIoBinding binding) => _session.RunWithBinding(_run, binding);

    public void Dispose()
    {
        foreach (var b in _bindings) b.Dispose();
        _bindings.Clear();
        foreach (var m in _memory) m.Dispose();
        _memory.Clear();
        _session.Dispose();
        _run.Dispose();
    }
}

public sealed class DpdfNet : IFilter
{
    public int BlockSamples => 480;
    private readonly Network _net;
    private readonly Stft _stft;
    private readonly OutputLevel _level;
    public float CorrectionDb => _level.CorrectionDb;
    private readonly float[] _frame = new float[960], _dry = new float[5 * 480];
    private readonly float[] _spec = new float[962], _enhanced = new float[962];
    private OrtIoBinding _current, _next;
    private static readonly string[] Inputs = ["spec", "state_in"], Outputs = ["spec_e", "state_out"];
    private int _offset;
    private bool _first = true;

    public DpdfNet(string folder, DspMode mode = DspMode.Auto)
    {
        var dsp = Dsp.Get(mode);
        _level = new OutputLevel(dsp);
        _stft = new Stft(dsp);
        _net = new(Path.Combine(folder, "dpdfnet2_48khz_hr.onnx"), 1);
        try
        {
            var meta = _net.Metadata;
            var state = new float[int.Parse(meta["state_size"], CultureInfo.InvariantCulture)];
            int i = 0;
            foreach (string key in new[] { "erb_norm_init", "spec_norm_init" })
                foreach (string text in meta[key].Split(','))
                    state[i++] = float.Parse(text, CultureInfo.InvariantCulture);
            var spec = _net.Bind(_spec, 1, 1, 481, 2);
            var enhanced = _net.Bind(_enhanced, 1, 1, 481, 2);
            var a = _net.Bind(state, state.Length);
            var b = _net.Zeros(state.Length);
            _current = _net.Prepare(Inputs, [spec, a], Outputs, [enhanced, b]);
            _next = _net.Prepare(Inputs, [spec, b], Outputs, [enhanced, a]);
        }
        catch { _net.Dispose(); throw; }
    }

    public float Process(ReadOnlySpan<float> input, Span<float> output, float strength, float gain, bool autoLevel = false)
    {
        if (input.Length != 480 || output.Length != 480) throw new ArgumentException();
        _frame.AsSpan(480).CopyTo(_frame);
        input.CopyTo(_frame.AsSpan(480));
        // One hop of STFT buffering plus four hops of internal model delay.
        var dry = _dry.AsSpan(_offset, 480);
        float peak = 0;
        if (_first)
        {
            output.Clear();
            _first = false;
        }
        else
        {
            _stft.Analyze(_frame, _spec);
            _net.Run(_current);
            (_current, _next) = (_next, _current);
            _stft.Synthesize(_enhanced, output);
            float a = Math.Clamp(strength, 0f, 1f);
            peak = _level.Apply(output, dry, a, gain, autoLevel);
        }
        _frame.AsSpan(480).CopyTo(dry);
        _offset = (_offset + 480) % _dry.Length;
        return peak;
    }
    public void Dispose() => _net.Dispose();
}

public static class VoiceSample
{
    public const int Seconds = 4;
    public const int Count = Seconds * 48000;

    // Select the loudest three seconds in a four-second recording. Reject
    // samples with almost no activity or sustained hard clipping.
    public static float[] Prepare(ReadOnlySpan<float> capture, DspMode mode = DspMode.Auto)
    {
        if (capture.Length != Count) throw new ArgumentException("録音は4秒必要です。");
        var speech = new float[Count / 3];
        new Converter3(Count, Dsp.Get(mode)).Down(capture, speech);
        try
        {
            double[] e = new double[Seconds * 100 + 1];
            int clipped = 0, start = 0;
            double max = 0;
            for (int i = 0; i < speech.Length; i++)
            {
                double s = speech[i];
                if (!double.IsFinite(s)) throw new InvalidDataException("マイクの音を取得できませんでした。");
                if (Math.Abs(s) > .99) clipped++;
                e[1 + i / 160] += s * s;
            }
            int active = e.Count(x => x > 160 * 1e-5);
            for (int i = 1; i < e.Length; i++)
            {
                e[i] += e[i-1];
                if (i >= 300 && e[i] - e[i-300] > max)
                {
                    max = e[i] - e[i-300];
                    start = (i-300) * 160;
                }
            }
            if (clipped > 300) throw new InvalidDataException("音が大きすぎます。マイクから少し離れてください。");
            if (active < 100 || max / 48000 < .00001)
                throw new InvalidDataException("声が小さいか短すぎます。4秒間続けて話してください。");
            return speech.AsSpan(start, 48000).ToArray();
        }
        finally { Array.Clear(speech); }
    }
}
