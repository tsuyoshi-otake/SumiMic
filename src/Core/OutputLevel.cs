namespace SumiMic.Core;

// One controller per stream. Measure the filtered signal in 10 ms frames,
// regardless of inference block size. The user's output trim follows AGC.
internal sealed class OutputLevel(Dsp dsp)
{
    internal const float TargetDb = -20f, MaxBoostDb = 12f, MaxCutDb = 18f;
    internal const float Ceiling = .89125f; // just below -1 dBFS sample peak
    private const float QuietPower = .00002512f; // -46 dBFS RMS
    private int _active, _quiet;
    private float _power, _gainDb, _applied = 1;

    internal float CorrectionDb { get; private set; }

    internal void Reset()
    {
        _active = _quiet = 0;
        CorrectionDb = _power = _gainDb = 0;
        _applied = 1;
    }

    public float Apply(Span<float> wet, ReadOnlySpan<float> dry, float blend, float trim, bool automatic)
    {
        if (!automatic)
        {
            Reset();
            return dsp.Mix(wet, dry, blend * trim, (1 - blend) * trim);
        }

        if (wet.Length % 480 != 0 || dry.Length < wet.Length)
            throw new ArgumentException("Invalid level control block");
        float peak = 0;
        for (int i = 0; i < wet.Length; i += 480)
        {
            Span<float> frame = wet.Slice(i, 480);
            // Leave headroom for a sudden loud input until the current frame's
            // limiter can see it. Never feed back manual trim into the detector.
            float rawPeak = dsp.Mix(frame, dry.Slice(i, 480), blend, 1 - blend, 8);
            Update(dsp.Energy480(frame) / 480, rawPeak);
            if (trim == 0)
            {
                frame.Clear();
                continue;
            }
            float demand = MathF.Pow(10, _gainDb / 20);
            float allowed = rawPeak > 0 ? Ceiling / (rawPeak * trim) : float.PositiveInfinity;
            // Limit both ramp endpoints using samples already in the current
            // block. No extra lookahead buffer. Recover gently after a transient.
            float start = Math.Min(_applied, allowed);
            if (_quiet != 0) demand = Math.Min(demand, Math.Max(1, start));
            float next = demand > start ? start + .15f * (demand - start) : demand;
            _applied = Math.Min(next, allowed);
            CorrectionDb = 20 * MathF.Log10(_applied);
            peak = Math.Max(peak, dsp.Ramp480(frame, start * trim, _applied * trim));
        }
        return peak;
    }

    private void Update(float power, float peak)
    {
        // Do not learn a gain from silence, faint residual noise or isolated
        // clicks. Hold across short pauses, then let the gain return to unity.
        if (power < QuietPower || peak * peak > 100 * power)
        {
            _active = 0;
            _quiet = Math.Min(_quiet + 1, 25);
            if (_quiet == 25)
            {
                _power = 0;
                _gainDb -= Math.Clamp(_gainDb, -.15f, .45f);
            }
            return;
        }

        _quiet = 0;
        _active = Math.Min(_active + 1, 3);
        // Smooth the active power for about 120 ms. A single loud syllable
        // should not pull the rest of a phrase down to the same peak level.
        _power = _power == 0 ? power : _power + .08f * (power - _power);
        float level = 10 * MathF.Log10(_power);
        // Taper the boost near the activity threshold instead of raising very
        // quiet material all the way to the maximum.
        float boost = MaxBoostDb * Math.Clamp((level + 46) / 10, 0, 1);
        float goal = Math.Clamp(TargetDb - level, -MaxCutDb, boost);
        if (goal < _gainDb) _gainDb += .20f * (goal - _gainDb);
        else if (_active == 3) _gainDb += Math.Min(.18f, .04f * (goal - _gainDb));
    }
}
