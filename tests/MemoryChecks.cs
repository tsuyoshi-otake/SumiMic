using System.Diagnostics;
using SumiMic.Core;

// One mode per fresh process. Includes the .NET host and the native ORT
// runtime. The checks-ui host adds a rendered window. Do not force a GC or flush the working set.
static class MemoryChecks
{
    public static void Run(string folder, string mode)
    {
        int ms = mode switch { "noise" or "raw" => 10, "voice" or "multi" or "both" => 80, "eco" => 160, _ => throw new ArgumentException(mode) };
        using var process = Process.GetCurrentProcess();
        void Report(string phase)
        {
            process.Refresh();
            const double mb = 1024 * 1024;
            Console.WriteLine($"{phase,-12} working {process.WorkingSet64/mb:F1} MiB, peak {process.PeakWorkingSet64/mb:F1} MiB, managed {GC.GetTotalMemory(false)/mb:F1} MiB");
        }
        var random = new Random(24);
        float[] Audio(int n) => Enumerable.Range(0,n).Select(_ => .25f * random.NextSingle() - .125f).ToArray();
        var voice = Audio(48000);
        var x = Audio(ms * 48);
        var y = new float[x.Length];
        Report("idle");
        for (int round = 0; round < 3; ++round)
        {
            using (IFilter filter = mode switch
            {
                "raw" => new Passthrough(),
                "noise" => new DpdfNet(folder),
                "both" => new CombinedFilter(folder, voice, ms, DspMode.Auto),
                "multi" => new VoxLock(folder, voice, ms, separation: VoiceSeparation.MultiTalker),
                _ => new VoxLock(folder, voice, ms)
            })
            {
                Report("loaded");
                long start = Stopwatch.GetTimestamp();
                for (int i = 0; i < 960/ms; ++i)
                {
                    filter.Process(x, y, 1, 1, true);
                    if (!float.IsFinite(y[^1])) throw new Exception("non-finite");
                }
                Console.WriteLine($"Pass {round+1}: {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F1} ms per 960 ms of audio");
                Report("active");
                if (filter is IIdleFilter idle)
                {
                    ((IStreamReset)filter).Reset();
                    idle.Suspend();
                    Report("usb-standby");
                    long wake = Stopwatch.GetTimestamp();
                    idle.Resume();
                    Console.WriteLine($"Reload {Stopwatch.GetElapsedTime(wake).TotalMilliseconds:F1} ms");
                    filter.Process(x, y, 1, 1, true);
                    Report("resumed");
                }
            }
            Report("stopped");
        }
    }
}
