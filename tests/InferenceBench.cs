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

    // CPU time measures the work that the filter needs for one second of
    // audio. Wall time also includes descheduling on shared machines.
    public static void MeasureCpu(string folder)
    {
        var random = new Random(355);
        float[] Signal(int count) => Enumerable.Range(0, count).Select(_ => .2f * random.NextSingle() - .1f).ToArray();
        var voice = Signal(48000);
        var input = Signal(40 * 160 * 48);
        var output = new float[160 * 48];
        (string Name, Func<IFilter> Create)[] cases =
        [
            ("raw", () => new Passthrough()),
            ("noise", () => new DpdfNet(folder)),
            ("voice", () => new VoxLock(folder, voice, 80)),
            ("multi", () => new VoxLock(folder, voice, 80, separation: VoiceSeparation.MultiTalker)),
            ("both", () => new CombinedFilter(folder, voice, 80, DspMode.Auto)),
            ("voice", () => new VoxLock(folder, voice, 160)),
            ("both", () => new CombinedFilter(folder, voice, 160, DspMode.Auto)),
            ("voice", () => new VoxLock(folder, voice, 40)),
            ("both", () => new CombinedFilter(folder, voice, 40, DspMode.Auto))
        ];
        using var process = Process.GetCurrentProcess();
        Console.WriteLine($"Synthetic 48 kHz, AGC on except raw, DSP {DspSupport.Name(DspMode.Auto)}, logical CPUs {Environment.ProcessorCount}");
        for (int round = 0; round < 3; round++)
        for (int i = 0; i < cases.Length; i++)
        {
            var test = cases[(i + 2 * round) % cases.Length];
            using var filter = test.Create();
            int n = filter.BlockSamples;
            for (int j = 0; j < Math.Max(10, 46080 / n); j++)
                filter.Process(input.AsSpan(j * n, n), output.AsSpan(0, n), 1, 1, true);

            process.Refresh();
            var startCpu = process.TotalProcessorTime;
            long start = Stopwatch.GetTimestamp();
            // Make the inexpensive bypass path long enough for the Windows CPU timer.
            int repeats = test.Name == "raw" ? 1000 : 1;
            for (int repeat = 0; repeat < repeats; repeat++)
            for (int offset = 0; offset < input.Length; offset += n)
                filter.Process(input.AsSpan(offset, n), output.AsSpan(0, n), 1, 1, true);
            double wall = Stopwatch.GetElapsedTime(start).TotalSeconds;
            process.Refresh();
            double cpu = (process.TotalProcessorTime - startCpu).TotalSeconds;
            if (!output.All(float.IsFinite)) throw new InvalidDataException("Non-finite filter output");
            double seconds = repeats * input.Length / 48000.0;
            Console.WriteLine(FormattableString.Invariant($"CPU pass={round + 1} mode={test.Name} block={n / 48} cpu_s_per_s={cpu / seconds:F6} wall_s_per_s={wall / seconds:F6}"));
        }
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
