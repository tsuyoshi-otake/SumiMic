using SumiMic.Core;

static class PlayoutChecks
{
    private static void Require(bool ok, string why)
    {
        if (!ok) throw new Exception(why);
    }

    public static void Run()
    {
        foreach (int ms in new[] { 10, 40, 80, 160 })
        {
            foreach (int delta in new[] { 0, -1, 1 }) Clocks(ms, 480 + delta);
        }
        Stalls();
        Replay(Enumerable.Range(0,480).Select(i => (float)Math.Cos(i*Math.PI / 120)).ToArray());
        Console.WriteLine("Playout startup, clocks, pitch, queue bounds, underrun and recovery OK");
    }

    private static void Clocks(int ms, int period)
    {
        // A 200 Hz signal repeats every 240 samples. A phase-aligned join
        // should leave all samples identical, even across ring wraparound.
        float[] tone = Enumerable.Range(0, 240).Select(i => (float)Math.Cos(i * Math.PI / 120)).ToArray();
        int block = ms * 48;
        float[] source = Enumerable.Range(0, block).Select(i => tone[i % 240]).ToArray();
        float[] stereo = new float[period * 2];
        var sink = new PlayoutBuffer(block, Dsp.Get());
        var previous = new OldPlayout(block);
        int first = -1, sample = 0;
        for (int tick = 0; tick < 6000; ++tick)
        {
            if (tick % (ms / 10) == 0)
            {
                sink.Write(source);
                previous.Write();
            }
            previous.Read(period, tick);
            sink.ReadStereo(stereo);
            if (first == -1 && stereo[0] == 0) continue;
            if (first == -1) first = tick;
            for (int i = 0; i < stereo.Length; i += 2)
            {
                if (stereo[i] != tone[sample++ % 240] || stereo[i] != stereo[i+1])
                    throw new Exception($"join {ms} ms / {period} @ {tick}, depth {sink.Count}, gaps {sink.Gaps}");
            }
        }
        Console.WriteLine($"Clock {ms} ms / {period}: first after packet {previous.First*10} -> {first*10} ms, " +
            $"gaps {previous.Gaps} -> {sink.Gaps}, trimmed/added {sink.Shortened/48}/{sink.Extended/48} ms");
        Require(first >= 0 && sink.Gaps == 0, "no interruption under gradual drift");
        if (period == 480)
        {
            Require(first * 10 == Math.Max(20, ms/2), "startup duration");
            Require(sink.Shortened == 0 && sink.Extended == 0, "unmodified at matched rates");
        }
        else Require(period < 480 ? sink.Shortened > 0 : sink.Extended > 0, "drift direction");
    }

    // A measured 0.2.0 Wine/WASAPI trace, stopping at capture overload.
    // The initial 1440-frame read is followed by 546 480-frame reads.
    // Each digit is the number of 480-frame writes before that read.
    // Only event order is stored. No recorded speech or device details.
    internal static void Replay(float[] audio)
    {
        const string writes =
            "000112111111011121111102111133311112020211031210201112020210011220120112020022" +
            "020201201112102020022111101022011200301201121240120011221110112102111112000212" +
            "020112111021111102201110211201111111111111111111111111111111111102111111110031" +
            "111110211110211111111102111012111111001220121112011110112111112101110030211111" +
            "002102201121110002321111110111210210031012020210201201210210210031020121012102" +
            "110120120120210201201210120121012021021111011211111111102111101202110211102110" +
            "211111003111111102101121002302021111110112020112101211000011111110111101000100";
        var sink = new PlayoutBuffer(480, Dsp.Get());
        var old = new OldPlayout(480);
        float[] pairs = new float[960];
        sink.ReadStereo(new float[2880]);
        old.Read(1440, 0);
        int pos = 0, tick = 0;
        foreach (char c in writes)
        {
            for (int n = c - '0'; n > 0; --n)
            {
                sink.Write(audio.AsSpan(pos % audio.Length, 480));
                old.Write();
                pos += 480;
            }
            old.Read(480, ++tick);
            sink.ReadStereo(pairs);
            for (int i = 0; i < pairs.Length; i += 2)
                if (!float.IsFinite(pairs[i]) || pairs[i] != pairs[i+1] || Math.Abs(pairs[i]) > 1)
                    throw new Exception("replay stereo or amplitude");
        }
        Console.WriteLine($"Replay {audio.Length} samples: gaps {old.Gaps} -> {sink.Gaps}, " +
            $"overruns {sink.Overruns}, underruns {sink.Underruns}, trimmed/added {sink.Shortened/48}/{sink.Extended/48} ms");
        Require(pos == 548 * 480 && old.Gaps == 10 && sink.Overruns == 0 && sink.Gaps < old.Gaps, "trace replay");
    }

    private static void Stalls()
    {
        var sink = new PlayoutBuffer(480, Dsp.Get());
        var old = new OldPlayout(480);
        var x = Enumerable.Repeat(.25f, 480).ToArray();
        var y = new float[960];
        // Render loses 100 ms across two scheduling stalls. New capacity
        // must not turn into an enduring 100 ms of added latency.
        for (int i = 0; i < 800; ++i)
        {
            sink.Write(x);
            old.Write();
            if (i is >= 50 and < 56 or >= 140 and < 144) continue;
            sink.ReadStereo(y);
            old.Read(480, i);
            if (i >= 2) Require(y[0] == .25f && y[^1] == .25f, "stall recovery");
        }
        Console.WriteLine($"Render stalls: gaps {old.Gaps} -> {sink.Gaps}, final queue {sink.Count/48} ms");
        Require(sink.Gaps == 0 && sink.Count <= 35 * 48 && old.Gaps > 0, "bounded catch-up");

        // Short reads and prolonged starvation must zero-fill only the
        // missing frames and count one underrun until re-primed.
        var tail = new float[2 * (sink.Count + 7)];
        int remaining = sink.Count;
        sink.ReadStereo(tail);
        Require(tail.Take(remaining*2).All(v => v == .25f) && tail.Skip(remaining*2).All(v => v == 0), "partial");
        sink.ReadStereo(y);
        Require(y.All(v => v == 0) && sink.Underruns == 1, "underrun silence");
        for (int i = 0; i < 5; ++i) sink.Write(x);
        sink.ReadStereo(y);
        Require(y.All(v => v == .25f), "recovery");
        for (int i = 0; i < 30; ++i) sink.Write(x);
        Require(sink.Overruns > 0 && sink.Count == 200*48, "bounded overflow");
        sink.Clear();
        sink.ReadStereo(y);
        Require(y.All(v => v == 0), "cleared queue");
    }

    // Count-only reference for 0.2.0, given the exact same packet sequence.
    private sealed class OldPlayout(int block)
    {
        private int _count;
        private bool _playing;
        public int First = -1, Gaps;
        public void Write()
        {
            if (_count + block > Math.Max(4800, block * 4)) { _count -= block; ++Gaps; }
            _count += block;
        }
        public void Read(int n, int tick)
        {
            if (!_playing && _count < Math.Max(Math.Max(1440, block + 480), n)) return;
            if (First == -1) First = tick;
            _playing = _count >= n;
            if (!_playing) ++Gaps;
            _count -= Math.Min(_count, n);
        }
    }
}
