using Microsoft.ML.OnnxRuntime;

namespace SumiMic.Core;

// These numbers are persisted. Value 3 was retired after v0.7.6.
public enum VoiceSeparation { Standard = 0, Focus = 1, MultiTalker = 2 }

public sealed class VoxLock : IFilter, IStreamReset, IIdleFilter
{
    private readonly VoxStream _model;
    private readonly VoiceResidual _residual = new();
    private readonly VoiceOverlap? _overlap;
    private readonly OutputLevel _level;
    public VoiceEngine Engine => _model.Engine;
    public float CorrectionDb => _level.CorrectionDb;
    private readonly Converter3 _decimator, _interpolator;
    private readonly float[] _low, _clean, _silence;
    public int BlockSamples => _silence.Length;

    public VoxLock(string folder, float[] sample, int milliseconds = 80, int threads = 1,
        DspMode mode = DspMode.Auto, VoiceSeparation separation = VoiceSeparation.Standard, bool useGpu = false,
        int gpuDevice = 0)
        : this(folder, sample, milliseconds, threads, mode, separation, null, useGpu ? () => gpuDevice : null) { }

    internal VoxLock(string folder, float[] sample, int milliseconds, int threads, DspMode mode,
        VoiceSeparation separation, VoiceEnrollment? enrollment, Func<int>? adapter = null)
    {
        if (milliseconds is not (40 or 80 or 160)) throw new ArgumentOutOfRangeException(nameof(milliseconds));
        var dsp = Dsp.Get(mode);
        _level = new OutputLevel(dsp);
        _low = new float[milliseconds * 16];
        _clean = new float[_low.Length];
        _silence = new float[milliseconds * 48];
        _decimator = new Converter3(BlockSamples, dsp);
        _interpolator = new Converter3(BlockSamples, dsp);
        if (!Enum.IsDefined(separation)) throw new ArgumentOutOfRangeException(nameof(separation));
        if (separation == VoiceSeparation.Focus) _overlap = new VoiceOverlap(sample, BlockSamples);
        _model = new VoxStream(folder, sample, _low.Length, threads, dsp, separation == VoiceSeparation.MultiTalker, enrollment, adapter);
    }

    public float Process(ReadOnlySpan<float> input, Span<float> output, float strength, float gain, bool autoLevel = false)
    {
        if (input.Length != BlockSamples || output.Length != BlockSamples) throw new ArgumentException();
        _decimator.Down(input, _low);
        _model.Process(_low, _clean);
        _residual.Apply(_low, _clean);
        _overlap?.Capture(input);
        _interpolator.Up(_clean, output);
        _overlap?.Apply(output);
        // No dry path in speaker mode, even at minimum strength or during stalls.
        return _level.Apply(output, _silence, 1, gain, autoLevel);
    }

    void IStreamReset.Reset()
    {
        _model.Reset();
        _decimator.Reset();
        _interpolator.Reset();
        _residual.Reset();
        _overlap?.Clear();
        _level.Reset();
    }

    void IIdleFilter.Suspend() => _model.Suspend();
    void IIdleFilter.Resume() => _model.Resume();

    public void Dispose()
    {
        _overlap?.Clear();
        _model.Dispose();
    }
}

// Streaming v2 ONNX interface. Speaker tensors are bound once and recurrent
// state ping-pongs between two sets of buffers for the lifetime of the call.
internal sealed unsafe class VoxStream : IDisposable
{
    internal const int Hop = 128, Tail = 384;
    private readonly int _length;
    private readonly Dsp _dsp;
    private readonly Network _net;
    internal VoiceEngine Engine => _net.Engine;
    private readonly VoiceEnrollment? _ownedEnrollment;
    private readonly Network.Binding _initial, _afterFirst;
    private readonly OrtValue _h0, _c0, _h1, _c1;
    private Network.Binding _current, _next;
    private readonly float[] _wav, _head, _frames, _firstFrames, _overlap = new float[Tail];
    private static readonly string[] Names = ["wav", "enroll_n", "k", "v", "h", "c"];
    private static readonly string[] Results = ["frames", "h_out", "c_out"];
    private static readonly float[] Gain = Normalization();
    private bool _first = true;

    private static float[] Normalization()
    {
        var g = new float[512];
        for (int i = 0; i < Hop; i++)
        {
            double norm = 0;
            for (int j = i; j < 512; j += Hop)
            {
                double w = .5 - .5 * Math.Cos(2 * Math.PI * j / 512);
                norm += w * w;
                g[j] = norm < 1e-11 ? 0 : (float)(-.5 / norm);
            }
        }
        return g;
    }

    internal VoxStream(string folder, float[] voice, int length, int threads, Dsp dsp, bool multiTalker = false,
        VoiceEnrollment? enrollment = null, Func<int>? adapter = null)
    {
        if (voice.Length != 48000 || length is not (640 or 1280 or 2560) || threads is < 1 or > 4)
            throw new ArgumentException(Tr("BadVoxLock"));
        _dsp = dsp;
        _length = length;
        _wav = new float[length + Tail];
        _head = new float[length + 256];
        int k = length / Hop;
        _frames = new float[k * 512];
        _firstFrames = new float[(k - 1) * 512];
        // The encoders share tensor shapes but their keys and values are specific to the separator.
        string prefix = multiTalker ? "multi_" : "";
        // The first and steady blocks have different lengths. Avoid retaining
        // a second allocation plan for the multi-talker graph.
        _net = new Network(Path.Combine(folder, prefix + "chunk_int8.onnx"), threads, memoryPattern: !multiTalker);
        try
        {
            if (enrollment == null) enrollment = _ownedEnrollment = new VoiceEnrollment();
            var (profile, key, value) = enrollment.Get(Path.Combine(folder, prefix + "enroll.onnx"), voice, threads);

            if (adapter != null) _net.PreferGpu(Path.Combine(folder, prefix + "voice_gpu.onnx"), length / 16, adapter);
            var h0 = _h0 = _net.Zeros(6, 32, 256);
            var c0 = _c0 = _net.Zeros(6, 32, 256);
            var h1 = _h1 = _net.Zeros(6, 32, 256);
            var c1 = _c1 = _net.Zeros(6, 32, 256);
            var wav = _net.Bind(_wav, 1, _wav.Length);
            var frames = _net.Bind(_frames, 1, k, 512);
            // The shorter first input advances the state from 0 to 1.
            _initial = _net.Prepare(Names, [_net.Bind(_head, 1, _head.Length), profile, key, value, h0, c0],
                Results, [_net.Bind(_firstFrames, 1, k - 1, 512), h1, c1]);
            _current = _afterFirst = _net.Prepare(Names, [wav, profile, key, value, h1, c1], Results, [frames, h0, c0]);
            _next = _net.Prepare(Names, [wav, profile, key, value, h0, c0], Results, [frames, h1, c1]);
        }
        catch { Dispose(); throw; }
    }

    public void Process(ReadOnlySpan<float> input, Span<float> output)
    {
        if (input.Length != _length || output.Length != _length) throw new ArgumentException();
        if (_first)
        {
            for (int i = 0; i < 256; i++) _head[i] = input[256-i];
            input.CopyTo(_head.AsSpan(256));
        }
        else input.CopyTo(_wav.AsSpan(Tail));
        _net.Run(_first ? _initial : _current);
        if (!_first) (_current, _next) = (_next, _current);
        input[^Tail..].CopyTo(_wav);

        float[] frames = _first ? _firstFrames : _frames;
        fixed (float* y = output, x = frames, o = _overlap, g = Gain)
        {
            // At start the first two hops describe mirrored padding.
            // Keep the output clock running with exactly 384 leading zeros.
            for (int j = 0; j < frames.Length / 512; j++)
            {
                int offset = (j + (_first ? 1 : 0)) * Hop;
                int phase = _first ? Math.Min(j, 3) : 3;
                _dsp.VoxOla(x + 512 * j, o, y + offset, g + phase * Hop);
            }
        }
        if (_first) output[..Tail].Clear();
        _first = false;
    }

    internal void Reset()
    {
        _first = true;
        _h0.GetTensorMutableDataAsSpan<float>().Clear();
        _c0.GetTensorMutableDataAsSpan<float>().Clear();
        _h1.GetTensorMutableDataAsSpan<float>().Clear();
        _c1.GetTensorMutableDataAsSpan<float>().Clear();
        if (_current != _afterFirst) (_current, _next) = (_next, _current);
        Array.Clear(_overlap);
        Array.Clear(_wav);
        Array.Clear(_head);
    }

    internal void Suspend() => _net.Suspend();
    internal void Resume() => _net.Resume();
    public void Dispose()
    {
        _net.Dispose();
        _ownedEnrollment?.Dispose();
    }
}
