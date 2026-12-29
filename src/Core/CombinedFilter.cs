namespace SumiMic.Core;

// Keep both models' streaming state. The 10 ms DPDFNet2 hops fit every
// VoxLock block. Only the last stage adjusts the output volume.
public sealed class CombinedFilter : IFilter
{
    private readonly IFilter _noise, _voice;
    private readonly float[] _stage;
    public int BlockSamples => _voice.BlockSamples;
    public float CorrectionDb => _voice.CorrectionDb;

    public CombinedFilter(string folder, float[] sample, int milliseconds, DspMode mode)
    {
        _voice = new VoxLock(folder, sample, milliseconds, mode: mode);
        try
        {
            _stage = new float[BlockSamples];
            _noise = new DpdfNet(folder, mode);
        }
        catch { _voice.Dispose(); throw; }
    }

    public float Process(ReadOnlySpan<float> input, Span<float> output, float strength, float gain, bool autoLevel = false)
    {
        if (input.Length != BlockSamples || output.Length != BlockSamples) throw new ArgumentException();
        for (int i = 0; i < input.Length; i += _noise.BlockSamples)
            _noise.Process(input.Slice(i, _noise.BlockSamples), _stage.AsSpan(i, _noise.BlockSamples), strength, 1);
        return _voice.Process(_stage, output, 1, gain, autoLevel);
    }

    public void Dispose()
    {
        Array.Clear(_stage);
        _noise.Dispose();
        _voice.Dispose();
    }
}
