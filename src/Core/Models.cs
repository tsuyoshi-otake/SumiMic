using System.Diagnostics;
using System.Globalization;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace SumiMic.Core;

public enum VoiceEngine { Cpu, DirectML, CpuFallback, CpuOverBudget, VoiceGpuOnly, NoiseGpuOnly }

public interface IFilter : IDisposable
{
    int BlockSamples { get; }
    VoiceEngine Engine => VoiceEngine.Cpu;
    float CorrectionDb { get; }
    // 48 kHz, mono, normalized float. Both buffers must have BlockSamples values.
    float Process(ReadOnlySpan<float> input, Span<float> output, float strength, float gain, bool autoLevel = false);
}

// Called only by the inference worker, between USB capture sessions.
// Retain the weights and enrollment, never the previous call's signal.
internal interface IStreamReset
{
    void Reset();
}

// For a long pause in USB reads, keep the speaker tensors but release the
// streaming session. Only the inference worker calls these methods.
internal interface IIdleFilter
{
    void Suspend();
    void Resume();
}

internal sealed class Network : IDisposable
{
    // Delay construction until Metadata or Prepare. VoxLock's one-shot
    // enrollment session is then gone before the streaming weights load.
    private readonly Func<InferenceSession> _load;
    private InferenceSession? _session;
    private GpuSession? _device;
    private string? _gpuModel;
    private Func<int>? _adapter;
    private int _budgetMs, _overruns;
    private volatile VoiceEngine _engine;
    internal VoiceEngine Engine => _engine;

    internal void PreferGpu(string path, int blockMs, Func<int> adapter)
    {
        // DPDFNet2 reads its state layout from the CPU package first. Do
        // not retain a second inference session while DirectML is active.
        _session?.Dispose();
        _session = null;
        _adapter = adapter;
        _gpuModel = path;
        _budgetMs = blockMs;
    }

    private InferenceSession Session => _session ??= _load();
    private readonly RunOptions _run;
    private readonly List<OrtValue> _memory = [];
    private readonly List<Binding> _bindings = [];
    public IReadOnlyDictionary<string, string> Metadata => Session.ModelMetadata.CustomMetadataMap;
    public Network(string path, int threads, bool prepack = true, bool oneShot = false, bool memoryPattern = true)
    {
        _load = () => Load(path, threads, prepack, oneShot, memoryPattern);
        _run = new RunOptions();
    }

    private static InferenceSession Load(string path, int threads, bool prepack, bool oneShot, bool memoryPattern)
    {
        using var opt = new SessionOptions
        {
            InterOpNumThreads = 1, IntraOpNumThreads = threads,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
            // Enrollment runs once. Keeping its intermediate allocations in
            // an arena until disposal only raises the startup high-water mark.
            EnableCpuMemArena = !oneShot,
            EnableMemoryPattern = memoryPattern,
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL
        };
        opt.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        string packed = Path.ChangeExtension(path, ".ort");
        if (File.Exists(packed))
        {
            if (!prepack) opt.AddSessionConfigEntry("session.disable_prepacking", "1");
            opt.AddSessionConfigEntry("session.use_memory_mapped_ort_model", "1");
            opt.AddSessionConfigEntry("session.use_ort_model_bytes_for_initializers", "1");
            return new InferenceSession(packed, opt);
        }
        return new InferenceSession(path, opt);
    }

    public OrtValue Bind(float[] data, params long[] dims)
    {
        var tensor = OrtValue.CreateTensorValueFromMemory(data, dims);
        _memory.Add(tensor);
        return tensor;
    }

    public OrtValue Zeros(params long[] dims)
    {
        var tensor = OrtValue.CreateAllocatedTensorValue(OrtAllocator.DefaultInstance, TensorElementType.Float, dims);
        _memory.Add(tensor);
        tensor.GetTensorMutableDataAsSpan<float>().Clear();
        return tensor;
    }

    // ORT's collection-based Run marshals the names and handles on every call.
    // All buffers are CPU tensors. Bind each state direction once so the hot
    // path only dispatches a native run and observes the same backing arrays.
    internal sealed class Binding(string[] inputs, OrtValue[] values, string[] outputs, OrtValue[] results)
    {
        internal GpuSession.Binding? Gpu { get; private set; }
        internal void Open(GpuSession device) => Gpu ??= new(device, values, results);

        internal OrtIoBinding? Active { get; private set; }

        internal void Open(InferenceSession session)
        {
            if (Active != null) return;
            Active = session.CreateIoBinding();
            for (int i = 0; i < inputs.Length; i++) Active.BindInput(inputs[i], values[i]);
            for (int i = 0; i < outputs.Length; i++) Active.BindOutput(outputs[i], results[i]);
        }

        internal void Close()
        {
            Gpu?.Dispose();
            Gpu = null;
            Active?.Dispose();
            Active = null;
        }
    }

    public Binding Prepare(string[] inputs, OrtValue[] values, string[] outputs, OrtValue[] results)
    {
        var binding = new Binding(inputs, values, outputs, results);
        _bindings.Add(binding);
        Open(binding);
        return binding;
    }

    private void Open(Binding binding)
    {
        if (_gpuModel == null) { binding.Open(Session); return; }
        try
        {
            binding.Open(_device ??= new GpuSession(_gpuModel, _adapter!()));
            _engine = VoiceEngine.DirectML;
        }
        catch (Exception ex) when (ex is InvalidOperationException or PlatformNotSupportedException
            or DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            FallBack(VoiceEngine.CpuFallback);
        }
    }

    private void FallBack(VoiceEngine reason)
    {
        // The input state and output state never alias. On a failed run the
        // original inputs can be retried without emitting a dry or stale block.
        _gpuModel = null;
        Suspend();
        Resume();
        _engine = reason;
    }

    public void Run(Binding binding)
    {
        if (binding.Gpu is { } gpu)
        {
            long start = Stopwatch.GetTimestamp();
            if (gpu.Run())
            {
                _overruns = Stopwatch.GetElapsedTime(start).TotalMilliseconds > _budgetMs ? _overruns + 1 : 0;
                if (_overruns >= 5) FallBack(VoiceEngine.CpuOverBudget);
                return;
            }
            FallBack(VoiceEngine.CpuFallback);
        }
        _session!.RunWithBinding(_run, binding.Active!);
    }

    internal void Suspend()
    {
        foreach (var binding in _bindings) binding.Close();
        _device?.Dispose();
        _device = null;
        _overruns = 0;
        _session?.Dispose();
        _session = null;
    }

    internal void Resume()
    {
        foreach (var binding in _bindings) Open(binding);
    }

    public void Dispose()
    {
        Suspend();
        _bindings.Clear();
        foreach (var m in _memory) m.Dispose();
        _memory.Clear();
        _run.Dispose();
    }
}

public sealed class DpdfNet : IFilter, IStreamReset, IIdleFilter
{
    public int BlockSamples => 480;
    public VoiceEngine Engine => _net.Engine;
    private readonly Network _net;
    private readonly Stft _stft;
    private readonly OutputLevel _level;
    public float CorrectionDb => _level.CorrectionDb;
    private readonly float[] _frame = new float[960], _dry = new float[5 * 480];
    private readonly float[] _spec = new float[962], _enhanced = new float[962];
    private Network.Binding _current, _next;
    private static readonly string[] Inputs = ["spec", "state_in"], Outputs = ["spec_e", "state_out"];
    private readonly OrtValue _stateA, _stateB;
    private readonly float[] _initialNorm;
    private readonly Network.Binding _firstBinding;
    private int _offset;
    private bool _first = true;

    public DpdfNet(string folder, DspMode mode = DspMode.Auto, bool useGpu = false, int gpuDevice = 0)
        : this(folder, mode, useGpu ? () => gpuDevice : null) { }

    internal DpdfNet(string folder, DspMode mode, Func<int>? adapter)
    {
        var dsp = Dsp.Get(mode);
        _level = new OutputLevel(dsp);
        _stft = new Stft(dsp);
        // Use the mapped FP32 weights directly. Keep prepacking enabled for
        // VoxLock, where the int8 kernels benefit from the extra copy.
        _net = new(Path.Combine(folder, "dpdfnet2_48khz_hr.onnx"), 1, prepack: false);
        try
        {
            var meta = _net.Metadata;
            var a = _stateA = _net.Zeros(int.Parse(meta["state_size"], CultureInfo.InvariantCulture));
            var state = a.GetTensorMutableDataAsSpan<float>();
            int i = 0;
            foreach (string key in new[] { "erb_norm_init", "spec_norm_init" })
                foreach (string text in meta[key].Split(','))
                    state[i++] = float.Parse(text, CultureInfo.InvariantCulture);
            _initialNorm = state[..i].ToArray();
            var spec = _net.Bind(_spec, 1, 1, 481, 2);
            var enhanced = _net.Bind(_enhanced, 1, 1, 481, 2);
            var b = _stateB = _net.Zeros(state.Length);
            if (adapter != null) _net.PreferGpu(Path.Combine(folder, "noise_gpu.onnx"), 10, adapter);
            _current = _firstBinding = _net.Prepare(Inputs, [spec, a], Outputs, [enhanced, b]);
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
    void IStreamReset.Reset()
    {
        _offset = 0;
        _first = true;
        Array.Clear(_frame);
        Array.Clear(_dry);
        _stft.Reset();
        var state = _stateA.GetTensorMutableDataAsSpan<float>();
        state.Clear();
        _initialNorm.CopyTo(state);
        _stateB.GetTensorMutableDataAsSpan<float>().Clear();
        if (_current != _firstBinding) (_current, _next) = (_next, _current);
        _level.Reset();
    }
    void IIdleFilter.Suspend() => _net.Suspend();
    void IIdleFilter.Resume() => _net.Resume();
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
        if (capture.Length != Count) throw new ArgumentException(Tr("NeedFour"));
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
                if (!double.IsFinite(s)) throw new InvalidDataException(Tr("CaptureFailed"));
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
            if (clipped > 300) throw new InvalidDataException(Tr("TooLoud"));
            if (active < 100 || max / 48000 < .00001)
                throw new InvalidDataException(Tr("TooQuiet"));
            return speech.AsSpan(start, 48000).ToArray();
        }
        finally { Array.Clear(speech); }
    }
}
