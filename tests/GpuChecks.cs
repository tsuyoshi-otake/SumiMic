using System.Diagnostics;
using SumiMic.Core;

// Run alongside the packaged gpu directory. No microphone or driver required.
internal static class GpuChecks
{
    internal static void Run(string models, bool expectFallback, int device)
    {
        float[] voice = Enumerable.Range(0, 48000).Select(i => .07f * MathF.Sin(.09f * i)).ToArray();
        Check("DPDFNet2", 10, gpu => new DpdfNet(models, useGpu: gpu, gpuDevice: device));
        foreach (var mode in Enum.GetValues<VoiceSeparation>())
        {
            foreach (int ms in new[] { 80, 40, 160 })
                Check(mode.ToString(), ms, gpu => new VoxLock(models, voice, ms, separation: mode,
                    useGpu: gpu, gpuDevice: device));
            Check($"{mode} + DPDFNet2", 80, gpu => new CombinedFilter(models, voice, 80,
                DspMode.Auto, mode, gpu, device));
        }

        void Check(string mode, int ms, Func<bool, IFilter> create)
        {
            using var filter = create(true);
            using var cpu = expectFallback ? create(false) : null;
            var input = new float[filter.BlockSamples];
            var output = new float[input.Length];
            var reference = new float[input.Length];
            var times = new List<double>();
            for (int block = 0; block < 12; block++)
            {
                if (block == 6)
                {
                    // Release all aliases before unloading the runtime's session.
                    ((IStreamReset)filter).Reset();
                    ((IIdleFilter)filter).Suspend();
                    ((IIdleFilter)filter).Resume();
                    if (cpu != null) ((IStreamReset)cpu).Reset();
                }
                voice.AsSpan(block * 71, input.Length).CopyTo(input);
                long start = Stopwatch.GetTimestamp();
                filter.Process(input, output, 1, 1);
                if (block % 6 >= 2) times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                var expected = expectFallback ? VoiceEngine.CpuFallback : VoiceEngine.DirectML;
                if (filter.Engine != expected || output.Any(x => !float.IsFinite(x)))
                    throw new Exception($"{mode} {ms} ms, block {block}: expected {expected}, got {filter.Engine}");
                if (cpu != null)
                {
                    cpu.Process(input, reference, 1, 1);
                    if (!output.AsSpan().SequenceEqual(reference)) throw new Exception("CPU retry differs");
                }
            }
            Console.WriteLine($"{mode} {ms} ms, {filter.Engine}, mean {times.Average():F2} ms, max {times.Max():F2} ms");
        }
    }
}
