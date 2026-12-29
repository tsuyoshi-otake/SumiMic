using SumiMic;
using SumiMic.Core;

static class LiveChecks
{
    internal static void Run()
    {
        using var live = new LiveStream();
        var raw = new Request(Job.Stream, "mic", "vb", false, null, 80, 1, 1, true,
            () => (1, 1, true), Live: live);
        live.Change(raw);
        using var filter = WindowsAudio.Load(raw);
        if (filter is not Passthrough || filter.BlockSamples != 480) throw new Exception("No models required");
        var input = Enumerable.Range(0, 480).Select(i => (i - 240) / 240f).ToArray();
        var output = new float[input.Length];
        for (int i = 0; i < 30; ++i) filter.Process(input, output, 1, 1, true);
        if (!output.SequenceEqual(input) || filter.CorrectionDb != 0) throw new Exception("Raw unity");
        filter.Process(output, output, 1, 0, true);
        if (output.Any(v => v != 0)) throw new Exception("Muted raw preview");
        filter.Process(input, output, 0, 1.5f, false);
        if (output[0] != -1 || output[120] != -.75f || output[^1] != 1) throw new Exception("Raw gain");

        using var pump = new AudioPump(filter, 1, 1, true);
        if (!live.Attach(raw, pump)) throw new Exception("Attach raw");
        for (int i = 0; i < 6; ++i) live.Push(input);
        if (!SpinWait.SpinUntil(() => pump.Status().queuedMs >= 50, 3000)) throw new Exception("No signal");
        var pairs = new float[960];
        live.PullStereo(pairs);
        if (pairs[0] != -1 || pairs[1] != -1) throw new Exception("Raw audio not routed");
        var isolated = raw with { Isolate = true };
        live.Change(isolated);
        live.PullStereo(pairs);
        if (pairs.Any(x => x != 0) || live.Attach(raw, pump) || pump.Status().queuedMs != 0)
            throw new Exception("Raw output leaked after enabling isolation");
        try { WindowsAudio.Load(isolated); throw new Exception("Missing profile bypass"); }
        catch (InvalidOperationException) { }
        pump.PullMono(output);
        if (output.Any(x => x != 0)) throw new Exception("Old USB source retained raw audio");
        Console.WriteLine("Unfiltered signal, trim, mute, stale audio flush and fail-closed switch OK");
    }

    private static void Enrollment(Request multi)
    {
        using var enrollment = new VoiceEnrollment();
        var standard = multi with { Separation = VoiceSeparation.Standard };
        var replacement = standard with { Voice = multi.Voice!.Reverse().ToArray() };
        var raw = standard with { Isolate = false, Voice = null };
        string path = Path.Combine(AppContext.BaseDirectory, "models");
        // Start each filter with fresh signal history. Only the enrollment
        // tensors may survive changes to block size, DSP or noise filtering.
        object? last = null;
        void Check(Request request, bool reuse)
        {
            int n = request.BlockMs * 48;
            var x = request.Voice!;
            var a = new float[n * 3];
            var b = new float[n * 3];
            using (var current = WindowsAudio.Load(request, enrollment))
                for (int i = 0; i < a.Length; i += n)
                    current.Process(x.AsSpan(i, n), a.AsSpan(i, n), 1, 1, true);
            if (enrollment.IsEmpty) throw new Exception("Missing enrollment");
            string model = request.Separation == VoiceSeparation.MultiTalker ? "multi_enroll.onnx" : "enroll.onnx";
            var key = enrollment.Get(Path.Combine(path, model), x, 1).Key;
            if (ReferenceEquals(last, key) != reuse) throw new Exception("Enrollment ownership");
            last = key;
            using (var fresh = WindowsAudio.Load(request))
                for (int i = 0; i < b.Length; i += n)
                    fresh.Process(x.AsSpan(i, n), b.AsSpan(i, n), 1, 1, true);
            if (!a.AsSpan().SequenceEqual(b)) throw new Exception("Stale enrollment or audio history");
        }
        Check(standard, false);
        if (!OperatingSystem.IsWindows())
        {
            foreach (var r in new[] { standard, standard with { ReduceNoise = true }, multi })
            {
                using var cpu = WindowsAudio.Load(r, enrollment);
                using var fallback = WindowsAudio.Load(r with { UseGpu = true });
                if (cpu.Engine != VoiceEngine.Cpu || fallback.Engine != VoiceEngine.CpuFallback)
                    throw new Exception("No device must select the CPU separator");
                var a = new float[cpu.BlockSamples];
                var b = new float[cpu.BlockSamples];
                for (int i = 0; i < 3; i++)
                {
                    cpu.Process(r.Voice.AsSpan(i * a.Length, a.Length), a, 1, 1);
                    fallback.Process(r.Voice.AsSpan(i * b.Length, b.Length), b, 1, 1);
                    if (!a.AsSpan().SequenceEqual(b)) throw new Exception("GPU fallback altered audio");
                }
            }
            last = enrollment.Get(Path.Combine(path, "enroll.onnx"), standard.Voice!, 1).Key;
            Console.WriteLine("GPU unavailable: CPU fallback bit-exact for standard, combined and multi-talker");
        }
        Check(standard with { BlockMs = 40, Separation = VoiceSeparation.Focus }, true);
        Check(standard with { ReduceNoise = true }, true);
        Check(replacement, false);
        Check(replacement with { Separation = VoiceSeparation.MultiTalker }, false);
        Check(replacement with { Separation = VoiceSeparation.MultiTalker, BlockMs = 160 }, true);
        using (WindowsAudio.Load(raw, enrollment))
            if (!enrollment.IsEmpty) throw new Exception("Enrollment retained in bypass");
        Check(standard, false);
        using (WindowsAudio.Load(raw with { ReduceNoise = true }, enrollment))
            if (!enrollment.IsEmpty) throw new Exception("Enrollment retained with noise only");
        Console.WriteLine("Live enrollment reuse, replacement, isolation and release OK");
    }

    // Exercise the production filter loop with synthetic devices and real DSP
    // and model files. No microphone or driver is accessed by this test.
    internal static void Models()
    {
        using var live = new LiveStream();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(50));
        var voice = Enumerable.Range(0, 48000).Select(i => .1f * MathF.Sin(i * .11f)).ToArray();
        var raw = new Request(Job.Stream, "mic", "vb", false, null, 80, 1, 1, true,
            () => (1, 1, true), Live: live);
        var multi = raw with { Isolate = true, Voice = voice, Separation = VoiceSeparation.MultiTalker };
        Enrollment(multi);
        Request[] changes = [multi, raw, raw with { ReduceNoise = true }, multi with { BlockMs = 40, ReduceNoise = true },
            multi with { BlockMs = 160, Separation = VoiceSeparation.Focus }, raw with { Gain = 1 }];
        int started = 0, stage = 0;
        bool pushed = false;
        var output = new float[960];
        var ended = new TaskCompletionSource<Exception>();
        live.Change(changes[stage]);
        WindowsAudio.RunFilters(live, changes[stage], () => started++, ended.Task, null, "", status =>
        {
            if (started != 1 || !ReferenceEquals(status.Applied, changes[stage])) throw new Exception("Wrong route");
            int budget = changes[stage].Isolate ? changes[stage].BlockMs : 10;
            if (status.BudgetMs != budget) throw new Exception("Block budget");
            if (!pushed)
            {
                live.Push(voice.AsSpan(0, Math.Max(30, budget) * 48));
                pushed = true;
                return;
            }
            if (status.QueuedMs < Math.Max(30, budget)) return;
            live.PullStereo(output);
            if (changes[stage].Unfiltered && output[2] != voice[1]) throw new Exception("Live raw mismatch");
            pushed = false;
            live.Change(++stage < changes.Length ? changes[stage] : raw with { InputId = "other" });
            live.PullStereo(output);
            if (output.Any(x => x != 0)) throw new Exception("Old output survived");
        }, stop.Token);
        if (stage != changes.Length || started != 1) throw new Exception("Route was interrupted");
        Console.WriteLine("Live multi -> unfiltered -> noise -> dual 40 -> focus 160 -> unfiltered, single device start OK");
    }
}
