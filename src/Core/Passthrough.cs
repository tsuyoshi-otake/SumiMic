namespace SumiMic.Core;

// Selected explicitly. Keep the manual trim (including mute) and clip
// only at full scale, without running inference or automatic gain.
public sealed class Passthrough(DspMode mode = DspMode.Auto) : IFilter
{
    private readonly Dsp _dsp = Dsp.Get(mode);
    public int BlockSamples => 480;
    public float CorrectionDb => 0;

    public float Process(ReadOnlySpan<float> input, Span<float> output, float strength, float gain, bool autoLevel = false)
    {
        if (input.Length != BlockSamples || output.Length != BlockSamples) throw new ArgumentException();
        input.CopyTo(output);
        return _dsp.Mix(output, input, gain, 0, 1);
    }

    public void Dispose() { }
}
