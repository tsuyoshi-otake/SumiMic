using Microsoft.ML.OnnxRuntime;

namespace SumiMic.Core;

public sealed class VoxLock : IFilter
{
    private readonly VoxStream _model;
    private readonly OutputLevel _level;
    public float CorrectionDb => _level.CorrectionDb;
    private readonly Converter3 _decimator, _interpolator;
    private readonly float[] _low, _clean, _silence;
    public int BlockSamples => _silence.Length;

    public VoxLock(string folder, float[] sample, int milliseconds = 80, int threads = 1, DspMode mode = DspMode.Auto)
    {
        if (milliseconds is not (40 or 80)) throw new ArgumentOutOfRangeException(nameof(milliseconds));
        var dsp = Dsp.Get(mode);
        _level = new OutputLevel(dsp);
        _low = new float[milliseconds * 16];
        _clean = new float[_low.Length];
        _silence = new float[milliseconds * 48];
        _decimator = new Converter3(BlockSamples, dsp);
        _interpolator = new Converter3(BlockSamples, dsp);
        _model = new VoxStream(folder, sample, _low.Length, threads, dsp);
    }

    public float Process(ReadOnlySpan<float> input, Span<float> output, float strength, float gain, bool autoLevel = false)
    {
        if (input.Length != BlockSamples || output.Length != BlockSamples) throw new ArgumentException();
        _decimator.Down(input, _low);
        _model.Process(_low, _clean);
        _interpolator.Up(_clean, output);
        // No dry path in speaker mode, even at minimum strength or during stalls.
        return _level.Apply(output, _silence, 1, gain, autoLevel);
    }

    public void Dispose() => _model.Dispose();
}

// Streaming v2 ONNX interface. Speaker tensors are bound once and recurrent
// state ping-pongs between two sets of buffers for the lifetime of the call.
internal sealed unsafe class VoxStream : IDisposable
{
    private const int Hop = 128, Tail = 384;
    private readonly int _length;
    private readonly Dsp _dsp;
    private readonly Network _net;
    private readonly OrtValue[] _in, _out;
    private readonly float[] _wav, _head, _frames, _firstFrames, _overlap = new float[Tail];
    private readonly OrtValue _regularInput, _regularOutput;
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

    internal VoxStream(string folder, float[] voice, int length, int threads, Dsp dsp)
    {
        if (voice.Length != 48000 || length is not (640 or 1280) || threads is < 1 or > 4)
            throw new ArgumentException("VoxLock の声の見本またはブロック長が不正です。");
        _dsp = dsp;
        _length = length;
        _wav = new float[length + Tail];
        _head = new float[length + 256];
        int k = length / Hop;
        _frames = new float[k * 512];
        _firstFrames = new float[(k - 1) * 512];
        _net = new Network(Path.Combine(folder, "chunk_int8.onnx"), threads);
        try
        {
            var profile = _net.Zeros(257, 376);
            var key = _net.Zeros(32, 2, 64, 298);
            var value = _net.Zeros(32, 2, 298, 64);
            using (var enroll = new Network(Path.Combine(folder, "enroll.onnx"), threads))
                enroll.Run(["enroll"], [enroll.Bind(voice, 1, voice.Length)],
                    ["enroll_n", "k", "v"], [profile, key, value]);

            _in = [_net.Bind(_head, 1, _head.Length), profile, key, value,
                   _net.Zeros(6, 32, 256), _net.Zeros(6, 32, 256)];
            _out = [_net.Bind(_firstFrames, 1, k - 1, 512),
                    _net.Zeros(6, 32, 256), _net.Zeros(6, 32, 256)];
            _regularInput = _net.Bind(_wav, 1, _wav.Length);
            _regularOutput = _net.Bind(_frames, 1, k, 512);
        }
        catch { _net.Dispose(); throw; }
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
        _net.Run(Names, _in, Results, _out);
        input[^Tail..].CopyTo(_wav);
        _in[0] = _regularInput;
        _out[0] = _regularOutput;
        (_in[4], _out[1]) = (_out[1], _in[4]);
        (_in[5], _out[2]) = (_out[2], _in[5]);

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

    public void Dispose() => _net.Dispose();
}
