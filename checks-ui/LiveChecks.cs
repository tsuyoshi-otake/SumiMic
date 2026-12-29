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
