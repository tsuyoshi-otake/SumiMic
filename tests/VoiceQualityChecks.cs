using SumiMic.Core;

internal static class VoiceQualityChecks
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception("Voice quality: " + message);
    }

    public static void Run()
    {
        foreach (var mode in SimdChecks.Modes)
        {
            var dsp = Dsp.Get(mode);
            var input = new float[48000];
            var lo = new float[input.Length / 3];
            var output = new float[input.Length];

            // Non-integral multiples of the FIR chunk are checked in SimdChecks.
            // The impulse verifies both the taps and their polyphase ordering.
            int lag = Converter3.RoundTripDelay;
            for (int phase = 0; phase < 3; phase++)
            {
                Array.Clear(input);
                input[phase] = 1;
                new Converter3(input.Length, dsp).Down(input, lo);
                new Converter3(input.Length, dsp).Up(lo, output);
                Require(Array.IndexOf(output, output.Max()) == lag + phase, "unexpected delay");
                Require(Math.Abs(output.Sum()-1) < .0001, "impulse area");
            }

            double RoundTrip(int hz)
            {
                for (int i = 0; i < input.Length; i++)
                    input[i] = (float)Math.Sin(2 * Math.PI * hz * i / 48000);
                new Converter3(input.Length, dsp).Down(input, lo);
                new Converter3(input.Length, dsp).Up(lo, output);
                double power = 0;
                for (int i = 480; i < output.Length; i++)
                    power += (double)output[i] * output[i];
                return 10 * Math.Log10(2 * power / (output.Length - 480));
            }
            foreach (int hz in new[] { 100, 1000, 4000, 6000, 6500 })
                Require(Math.Abs(RoundTrip(hz)) < .01, "passband " + hz);
            double high = RoundTrip(7000);
            Require(high is > -.25 and < .01, "consonant band");
            Require(RoundTrip(8100) < -70 && RoundTrip(9000) < -72 && RoundTrip(12000) < -80, "alias rejection");
            Console.WriteLine($"{mode} FIR round trip: 7 kHz {high:F2} dB, delay {lag} samples");
        }
        Residual();
        Overlap();
    }

    private static void Overlap()
    {
        const int rate = 48000, length = 160 * 48 * 10;
        const int delay = VoxStream.Tail * 3 + Converter3.RoundTripDelay;
        static float Tone(int hz, int sample) => .04f * (float)Math.Sin(2 * Math.PI * hz * sample / rate);
        // Swap high and low reference pitches. The heuristic must work in
        // both directions, and must not reject a pitch change by itself.
        foreach (var (target, other) in new[] { (160, 320), (320, 160) })
        {
            float[] profile = Enumerable.Range(0, 48000).Select(i => Tone(target, 3*i)).ToArray();
            float[] mic = new float[length], estimate = new float[length], solo = new float[length];
            for (int i = 0; i < length; i++)
            {
                solo[i] = Tone(other, i);
                mic[i] = solo[i] + Tone(target, i);
                if (i >= delay) estimate[i] = Tone(i < rate ? other : target, i - delay) * 1.05f;
            }
            float[] Run(float[] sample, float[] source, float[] isolated, int ms)
            {
                int block = ms * 48;
                var stage = new VoiceOverlap(sample, block);
                float[] y = isolated.ToArray();
                long allocated = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < y.Length; i += block)
                {
                    stage.Capture(source.AsSpan(i, block));
                    stage.Apply(y.AsSpan(i, block));
                }
                Require(allocated == GC.GetAllocatedBytesForCurrentThread(), "overlap allocations");
                stage.Clear();
                return y;
            }
            var focused = Run(profile, mic, estimate, 40);
            foreach (int ms in new[] { 80, 160 })
                SimdChecks.Equal(focused, Run(profile, mic, estimate, ms), "overlap block invariance");
            for (int i = 0; i < length; i++)
            {
                Require(Math.Abs(focused[i]) <= Math.Abs(estimate[i]), "overlap amplification");
                if (i >= rate / 2 && i < rate)
                    Require(Math.Abs(focused[i]) <= .6f * Math.Abs(estimate[i]), "sustained mismatch");
                if (i >= rate * 3 / 2) Require(focused[i] == estimate[i], "returning target");
            }
            var zero = new float[length];
            Require(Run(profile, mic, zero, 80).SequenceEqual(zero), "dry input leaked");
            Require(Run(new float[48000], mic, estimate, 80).SequenceEqual(estimate), "unreliable profile");
            var alone = Run(profile, solo, estimate, 80);
            Require(alone.AsSpan(0, rate).SequenceEqual(estimate.AsSpan(0, rate)), "pitch alone");
        }
        Console.WriteLine("Overlap focus: swapped voices, recovery, no dry path, allocation and block invariance OK");
    }

    private static void Residual()
    {
        const int n = VoxStream.Hop;
        var stage = new VoiceResidual();
        var mixture = new float[n];
        var clean = new float[n];
        void Process(float input, float isolated)
        {
            Array.Fill(mixture, input);
            Array.Fill(clean, isolated);
            stage.Apply(mixture, clean);
        }

        for (int i = 0; i < 64; i++)
        {
            Process(.0002f, .00019f);
            Require(clean.All(x => x == .00019f), "faint isolated speech");
        }
        // A louder mixture does not affect the earlier 24 ms of output.
        for (int i = 0; i < VoxStream.Tail/n + 12; i++)
        {
            Process(.08f, .0002f);
            Require(clean.All(x => x == .0002f), "word ending or alignment");
        }
        for (int i = 0; i < 64; i++)
        {
            Process(.08f, .0002f);
            Require(clean.All(x => x >= .00005f && x <= .0002f), "no gate, no amplification");
        }
        Require(clean[^1] < .00007f, "sustained residue");
        Process(.08f, -.03f);
        Require(clean.Skip(16).All(x => x == -.03f), "returning speech");
        Process(.08f, 0);
        Require(clean.All(x => x == 0), "never add the original microphone");

        float[] x = new float[n * 160], y = new float[x.Length];
        for (int i = 0; i < x.Length; i++)
        {
            x[i] = i % 7 == 1 ? .16f : .06f;
            y[i] = (i / n) % 36 < 27 ? -.0006f : .02f;
        }
        float[] reference = (float[])y.Clone();
        new VoiceResidual().Apply(x, reference);
        foreach (int ms in new[] { 40, 80, 160 })
        {
            float[] test = (float[])y.Clone();
            var residual = new VoiceResidual();
            int k = 16 * ms;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < x.Length; i += k)
                residual.Apply(x.AsSpan(i,k), test.AsSpan(i,k));
            Require(before == GC.GetAllocatedBytesForCurrentThread(), "allocation in steady state");
            SimdChecks.Equal(reference, test, $"Residual across {ms} ms blocks");
        }
        Console.WriteLine("VoxLock residual alignment, low voice, endings, recovery, silence and block invariance OK");
    }
}
