namespace SumiMic.Core;

// VoxLock can leave a faint copy of a competing voice in a pause. Only
// attenuate when the model has already rejected nearly all of the input.
// A quiet speaker alone has a low absolute level but a high retained ratio.
internal sealed class VoiceResidual
{
    private const int Hop = VoxStream.Hop;
    // The 24 ms model delay is three 8 ms hops. Retain powers, never audio.
    private readonly float[] _powers = new float[VoxStream.Tail / Hop];
    private int _position, _quiet;
    private float _gain = 1;

    internal void Reset()
    {
        Array.Clear(_powers);
        _position = _quiet = 0;
        _gain = 1;
    }

    internal void Apply(ReadOnlySpan<float> mixture, Span<float> isolated)
    {
        if (mixture.Length != isolated.Length || mixture.Length % Hop != 0)
            throw new ArgumentException("Expected complete VoxLock hops.");
        for (int i = 0; i < isolated.Length; i += Hop)
        {
            float input = 0, output = 0;
            for (int j = i; j < i + Hop; j++)
            {
                input += mixture[j] * mixture[j];
                output += isolated[j] * isolated[j];
            }
            float aligned = _powers[_position];
            _powers[_position] = input;
            _position = (_position + 1) % _powers.Length;

            // Below both -50 dBFS and -23 dB relative to the time-aligned
            // input. Hold the previous level for 96 ms to protect word ends.
            float limit = Math.Min(Hop * 1e-5f, aligned * .005f);
            float next = 1;
            if (output < limit)
            {
                if (_quiet < 12) _quiet++;
                else
                {
                    // Soft reduction down to -12 dB. Never gate the stream.
                    float target = .25f + .75f * MathF.Sqrt(output / limit);
                    next = _gain + .2f * (target - _gain);
                }
            }
            else _quiet = 0;
            if (_gain == 1 && next == 1) continue;

            // Open within the first millisecond of a returning consonant.
            int ramp = next > _gain ? 16 : Hop;
            for (int j = 0; j < ramp; j++)
                isolated[i + j] *= _gain + (next - _gain) * ((j + 1f) / ramp);
            for (int j = ramp; j < Hop; j++) isolated[i + j] *= next;
            _gain = next;
        }
    }
}
