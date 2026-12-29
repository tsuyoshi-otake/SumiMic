using System.Diagnostics;
using System.Runtime.InteropServices;
using SumiMic.Core;

// Measure only the steady-state filter path. Device I/O, reporting, model load,
// voice registration, warmup and test allocations are outside the measurement.
static class InferenceBench
{
    public static void Run(string folder, string? fixture)
    {
        var random = new Random(355);
        float[] Read(string file, int length)
        {
            if (fixture != null)
                return MemoryMarshal.Cast<byte, float>(File.ReadAllBytes(Path.Combine(fixture, file + ".f32"))).ToArray();
            var x = new float[length];
            for (int i = 0; i < length; ++i) x[i] = .2f * random.NextSingle() - .1f;
            return x;
        }
        var voice = Read("voice", 48000);
        var keys = Read("keys48", 6 * 48000);
        var talk = Read("talk48", 6 * 48000);
        using (var filter = new DpdfNet(folder)) Measure("DPDFNet2", keys, 480, filter);
        using var low = new VoxLock(folder, voice, 40);
        using var normal = new VoxLock(folder, voice, 80);
        using var eco = new VoxLock(folder, voice, 160);
        Measure("VoxLock", talk, 160 * 48, low, normal, eco);
    }

    // Rotate which engine goes first, feeding each the same 160 ms segment.
    // This limits bias from changing CPU load over the course of the test.
    private static void Measure(string name, float[] x, int quantum, params IFilter[] filters)
    {
        int rounds = x.Length / quantum;
        if (rounds < 10) throw new ArgumentException("Audio must contain at least 10 rounds");
        var y = new float[quantum];
        long[] bytes = new long[filters.Length];
        double[][] timing = new double[filters.Length][];
        for (int j = 0; j < filters.Length; ++j)
        {
            int n = filters[j].BlockSamples;
            timing[j] = new double[rounds * quantum / n];
            for (int i = 0; i < 10; ++i)
                filters[j].Process(x.AsSpan(i*n,n), y.AsSpan(0,n), 1, 1, true);
        }
        for (int r = 0; r < rounds; ++r)
        for (int k = 0; k < filters.Length; ++k)
        {
            int j = (k + r) % filters.Length;
            var filter = filters[j];
            int n = filter.BlockSamples;
            long startBytes = GC.GetAllocatedBytesForCurrentThread();
            for (int i = r*quantum; i < (r+1)*quantum; i += n)
            {
                long start = Stopwatch.GetTimestamp();
                filter.Process(x.AsSpan(i,n), y.AsSpan(0,n), 1, 1, true);
                timing[j][i/n] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            bytes[j] += GC.GetAllocatedBytesForCurrentThread() - startBytes;
        }
        for (int j = 0; j < filters.Length; ++j)
        {
            int budget = filters[j].BlockSamples / 48;
            double[] times = timing[j];
            Array.Sort(times);
            double p95 = times[(int)Math.Ceiling(.95 * times.Length)-1];
            Console.WriteLine($"{name} / {budget} ms, {times.Length} blocks: mean {times.Average():F2} ms, " +
                $"p50 {times[(times.Length-1)/2]:F2} ms, p95 {p95:F2} ms, RTF {times.Average()/budget:F3}, " +
                $"over budget {times.Count(t => t > budget)}, managed {bytes[j]} B ({(double)bytes[j]/times.Length:F1} B/block)");
        }
    }
}
