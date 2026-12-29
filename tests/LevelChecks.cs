using SumiMic.Core;

static class LevelChecks
{
    static void Require(bool ok, string reason)
    {
        if (!ok) throw new Exception("AGC " + reason);
    }

    static double Db(ReadOnlySpan<float> samples)
    {
        double power = 0;
        foreach (double x in samples) power += x * x;
        return 10 * Math.Log10(power / samples.Length + 1e-30);
    }

    static float[] Tone(double db, int n = 480)
    {
        var samples = new float[n];
        double a = Math.Sqrt(2) * Math.Pow(10, db/20);
        for (int i = 0; i < n; ++i) samples[i] = (float)(a * Math.Sin(2 * Math.PI * (i%48) / 48));
        return samples;
    }

    public static void Run()
    {
        float[]? reference = null;
        float[] waveform = [..Tone(-32,480*240), ..Tone(-8,480*80),
            ..Tone(-60,480*128), ..Tone(-28,480*160)];
        // Full scale jumps, a clipped input, and a non-finite sample.
        waveform[480*240] = 1.02f;
        waveform[480*290+31] = -1.7f;
        waveform[480*470+15] = float.NaN;
        var dry = new float[7680];

        foreach (var mode in SimdChecks.Modes)
        {
            var dsp = Dsp.Get(mode);
            var probe = Tone(-6);
            double expected = probe.Sum(x => (double)x*x);
            Require(Math.Abs(dsp.Energy480(probe) - expected) < .001, "sum of squares");
            float[] ramp = Enumerable.Repeat(1f,480).ToArray();
            Require(dsp.Ramp480(ramp, .25f, .75f) == .75f, "ramp peak");
            for (int i = 0; i < 480; i++)
                Require(Math.Abs(ramp[i] - (.25f + .5f*(i+1)/480)) < 1e-6, "ramp order");

            foreach (int n in new[] {480, 1920, 3840, 7680})
            {
                var agc = new OutputLevel(dsp);
                float[] actual = (float[])waveform.Clone();
                for (int i = 0; i < actual.Length; i += n)
                {
                    float peak = agc.Apply(actual.AsSpan(i,n), dry, 1, 1, true);
                    Require(peak <= .891251 && peak == actual.AsSpan(i,n).ToArray().Max(Math.Abs), "ceiling/meter");
                    Require(agc.CorrectionDb <= 12.001f, "max gain");
                }
                reference ??= actual;
                SimdChecks.Equal(reference, actual, $"{mode} AGC / {n}");
                double quiet = Db(actual.AsSpan(480*220,480*20));
                double loud = Db(actual.AsSpan(480*300,480*20));
                double floor = Db(actual.AsSpan(480*430,480*18));
                Require(Math.Abs(quiet + 20) < .20 && Math.Abs(loud + 20) < .20, "convergence");
                Require(Math.Abs(floor + 60) < .2, "return to unity");
                if (n == 480)
                    Console.WriteLine($"{mode} AGC settled RMS dBFS: -32 -> {quiet:F2}, -8 -> {loud:F2}, -60 -> {floor:F2}");
            }

            var levels = new OutputLevel(dsp);
            var quietFrame = Tone(-32);
            var temp = new float[480];
            for (int i = 0; i < 240; ++i)
            {
                quietFrame.CopyTo(temp,0);
                levels.Apply(temp, dry, 1, 1, true);
            }
            float before = levels.CorrectionDb;
            Require(before > 11 && before <= 12, "quiet boost");
            for (int i = 0; i < 160; ++i)
            {
                Array.Clear(temp);
                Require(levels.Apply(temp, dry, 1, 1, true) == 0, "silent output");
                Require(levels.CorrectionDb <= before + .05, "silence gain runaway");
            }
            Require(Math.Abs(levels.CorrectionDb) < .1, "hold release");
            Array.Fill(temp, .2f);
            temp[15] = -1.3f;
            Require(levels.Apply(temp, dry, 1, 1.5f, true) <= .891251, "trim + limiter");
            Array.Fill(temp, .4f);
            Require(levels.Apply(temp, dry, 1, 0, true) == 0 && temp.All(x=>x==0), "mute");
            quietFrame.CopyTo(temp,0);
            levels.Apply(temp, dry, 1, .5f, false);
            Require(temp.Zip(quietFrame).All(p => p.First == .5f * p.Second) && levels.CorrectionDb == 0, "manual bypass");
            for (int i = 0; i < 170; i++)
            {
                temp = Tone(-20);
                levels.Apply(temp, dry, 1, .5f, true);
            }
            Require(Math.Abs(Db(temp) + 26.02) < .02, "post-AGC trim");
        }
        Console.WriteLine("AGC bit-exact across DSP modes and block sizes, limiter, silence, mute and manual gain OK");
    }

    // Simulate a quieter and louder microphone on the same speech recording.
    public static void Speech(float[] source)
    {
        float[] dry = new float[480];
        double[] results = new double[2];
        for (int j = 0; j < 2; ++j)
        {
            var levels = new OutputLevel(Dsp.Get());
            var signal = source.Select(v => v * (j == 0 ? .65f : 2.6f)).ToArray();
            double start = Db(signal.AsSpan(48000));
            for (int i = 0; i < signal.Length; i += 480)
                levels.Apply(signal.AsSpan(i, 480), dry, 1, 1, true);
            results[j] = Db(signal.AsSpan(48000));
            Console.WriteLine($"Speech RMS excluding first second: {start:F2} -> {results[j]:F2} dBFS");
        }
        Require(Math.Abs(results[1]-results[0]) < 3, "voice dynamics");
    }
}
