using SumiMic;
using SumiMic.Core;

internal static class PreviewChecks
{
    private sealed class Probe(bool focus, Action release) : IFilter
    {
        public int BlockSamples => 3840;
        public float CorrectionDb => 0;
        public float Process(ReadOnlySpan<float> input, Span<float> output, float strength, float gain, bool autoLevel)
        {
            for (int i = 0; i < input.Length; i++) output[i] = input[i] * (focus ? .25f : .5f);
            return 0;
        }
        public void Dispose() => release();
    }

    public static void Run()
    {
        foreach (var separation in Enum.GetValues<VoiceSeparation>())
        foreach (bool cancel in new[] { false, true })
        {
            bool focus = separation != VoiceSeparation.Standard;
            var request = new Request(Job.Test, "mic", null, true, null, 80, 1, 1, true,
                () => (1, 1, true), Separation: separation);
            int records = 0, loads = 0, live = 0;
            var played = new List<float[]>();
            using var source = new CancellationTokenSource();
            IFilter Load(Request r)
            {
                if (++live != 1 || r.Separation != (loads++ == 1 ? separation : VoiceSeparation.Standard)) throw new Exception("preview model order");
                return new Probe(r.Separation != VoiceSeparation.Standard, () => live--);
            }
            void Record(float[] y)
            {
                records++;
                y[0] = .25f;
                y[VoiceSample.Count - 1] = -.25f;
            }
            void Play(float[] y)
            {
                float expected = played.Count == 0 ? .125f : .0625f;
                if (y[0] != expected || y[VoiceSample.Count - 1] != -expected)
                    throw new Exception("reused processed audio");
                played.Add(y);
                if (cancel) source.Cancel();
            }
            try { WindowsAudio.Preview(request, Load, Record, Play, _ => { }, source.Token); }
            catch (OperationCanceledException) when (cancel) { }
            if (records != 1 || live != 0 || loads != (focus && !cancel ? 2 : 1) ||
                played.Count != loads || played.Any(y => y.Any(v => v != 0)))
                throw new Exception("preview count, cleanup or cancellation");
        }
        // The setup wizard previews the same model as a call, exactly once.
        var setup = new Request(Job.Test, "mic", null, true, null, 80, 1, 1, true,
            () => (1, 1, true), Separation: VoiceSeparation.MultiTalker, Compare: false);
        int previews = 0;
        WindowsAudio.Preview(setup, r =>
        {
            if (r.Separation != VoiceSeparation.MultiTalker) throw new Exception("setup model");
            return new Probe(true, () => { });
        }, y => y[0] = 1, y =>
        {
            if (y[0] != .25f) throw new Exception("setup preview");
            previews++;
        }, _ => { }, CancellationToken.None);
        if (previews != 1) throw new Exception("unexpected setup comparison");
        Console.WriteLine("Single capture, ordered comparison, cancellation and clearing preview buffers OK");
    }
}
