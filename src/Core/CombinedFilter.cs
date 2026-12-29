namespace SumiMic.Core;

// Keep both models' streaming state. The 10 ms DPDFNet2 hops fit every
// VoxLock block. Only the last stage adjusts the output volume.
public sealed class CombinedFilter : IFilter, IStreamReset, IIdleFilter
{
    private readonly DpdfNet _noise;
    private readonly VoxLock _voice;
    private readonly float[] _stage;
    public int BlockSamples => _voice.BlockSamples;
    public VoiceEngine Engine => _voice.Engine;
    public float CorrectionDb => _noise.CorrectionDb;

    public CombinedFilter(string folder, float[] sample, int milliseconds, DspMode mode,
        VoiceSeparation separation = VoiceSeparation.Standard)
        : this(folder, new VoxLock(folder, sample, milliseconds, mode: mode, separation: separation), mode) { }

    internal CombinedFilter(string folder, VoxLock voice, DspMode mode)
    {
        _voice = voice;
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
        // Preserve the speaker cues in the original microphone signal. Even
        // at zero noise reduction, DPDFNet2's delayed dry path is isolated.
        _voice.Process(input, _stage, 1, 1);
        float peak = 0;
        for (int i = 0; i < input.Length; i += _noise.BlockSamples)
        {
            var source = _stage.AsSpan(i, _noise.BlockSamples);
            peak = Math.Max(peak, _noise.Process(source, output.Slice(i, source.Length), strength, gain, autoLevel));
        }
        return peak;
    }

    void IStreamReset.Reset()
    {
        ((IStreamReset)_voice).Reset();
        ((IStreamReset)_noise).Reset();
        Array.Clear(_stage);
    }

    void IIdleFilter.Suspend()
    {
        ((IIdleFilter)_voice).Suspend();
        ((IIdleFilter)_noise).Suspend();
    }

    void IIdleFilter.Resume()
    {
        ((IIdleFilter)_voice).Resume();
        ((IIdleFilter)_noise).Resume();
    }

    public void Dispose()
    {
        Array.Clear(_stage);
        _noise.Dispose();
        _voice.Dispose();
    }
}
