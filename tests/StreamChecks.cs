using System.Diagnostics;
using SumiMic.Core;

static class StreamChecks
{
    private sealed class HalfLevel(bool fail = false, int block = 480) : IFilter
    {
        public int BlockSamples => block;
        public float CorrectionDb => 0;
        public int Calls;
        public float Process(ReadOnlySpan<float> input, Span<float> output, float strength, float gain, bool autoLevel = false)
        {
            if (fail) throw new InvalidOperationException("simulated inference error");
            for (int i = 0; i < input.Length; i++) output[i] = input[i] * .5f * gain;
            Interlocked.Increment(ref Calls);
            return 0;
        }
        public void Dispose() { }
    }

    static void Require(bool ok, string why)
    {
        if (!ok) throw new Exception(why);
    }

    private sealed class Slow : IFilter, IStreamReset
    {
        public int BlockSamples => 480;
        public float CorrectionDb => 0;
        public readonly ManualResetEventSlim Started = new(), Finish = new();
        public int Calls, Resets;
        public float Process(ReadOnlySpan<float> input, Span<float> output, float strength, float gain, bool autoLevel)
        {
            if (Interlocked.Increment(ref Calls) == 1)
            {
                Started.Set();
                if (!Finish.Wait(3000)) throw new TimeoutException();
            }
            input.CopyTo(output);
            return 0;
        }
        public void Reset() => Interlocked.Increment(ref Resets);
        public void Dispose() { Started.Dispose(); Finish.Dispose(); }
    }

    private static void Demand()
    {
        using var filter = new Slow();
        using var pump = new AudioPump(filter, 1, 1, onDemand: true);
        var x = Enumerable.Repeat(.75f, 480).ToArray();
        var y = new float[480];
        // Far beyond the queue capacity. Keep the input meter, skip all inference.
        for (int i = 0; i < 300; i++) pump.Push(x);
        Require(pump.WaitingForReader && pump.Status() is { input:.75f, error:null } &&
            filter.Calls == 0, "idle USB ran inference or filled queue");
        pump.PullMono(y);
        pump.Push(x);
        Require(filter.Started.Wait(2000), "no inference after USB start");
        pump.Push(x.AsSpan(0, 240));
        pump.PauseOutput();
        pump.Push(x);
        pump.PullMono(y);
        Require(y.All(v => v == 0), "old output after reconnect");
        Array.Fill(x, -.25f);
        for (int i = 0; i < 4; i++) pump.Push(x);
        filter.Finish.Set();
        Require(SpinWait.SpinUntil(() => pump.Status().queuedMs >= 40, 2000), "no output after reconnect");
        pump.PullMono(y);
        Require(y.All(v => v == -.25f) && filter.Resets == 1 && filter.Calls == 5,
            "old partial input or in-flight result escaped on reconnect");
        Thread.Sleep(230);
        pump.Push(x);
        Require(SpinWait.SpinUntil(() => Volatile.Read(ref filter.Resets) == 2, 2000) &&
            pump.WaitingForReader && filter.Calls == 5 && pump.Status().queuedMs == 0, "reader timeout");
        Console.WriteLine("USB idle, reader timeout and immediate reconnect during inference OK");
    }

    private sealed class Standby(bool failOnResume) : IFilter, IIdleFilter
    {
        public int BlockSamples => 480;
        public float CorrectionDb => 0;
        public int Suspends, Resumes, Calls;
        public readonly ManualResetEventSlim Waking = new(), Ready = new();
        public void Suspend() => Interlocked.Increment(ref Suspends);
        public void Resume()
        {
            Waking.Set();
            if (!Ready.Wait(3000)) throw new TimeoutException();
            if (failOnResume) throw new InvalidOperationException("simulated reload failure");
            Interlocked.Increment(ref Resumes);
        }
        public float Process(ReadOnlySpan<float> input, Span<float> output, float strength, float gain, bool autoLevel)
        {
            if (Suspends != Resumes) throw new Exception("processed while asleep");
            input.CopyTo(output);
            Interlocked.Increment(ref Calls);
            return 0;
        }
        public void Dispose() { Waking.Dispose(); Ready.Dispose(); }
    }

    private static void LongPause(bool failOnResume)
    {
        var filter = new Standby(failOnResume);
        using var pump = AudioPump.Start(() => filter, _ => { }, DspMode.Auto, onDemand: true, idleMs: 80);
        var x = Enumerable.Repeat(.75f, 480).ToArray();
        var y = new float[480];
        Require(SpinWait.SpinUntil(() => Volatile.Read(ref filter.Suspends) == 1, 2000), "USB standby");
        pump.Push(x);
        Require(filter.Calls == 0 && !filter.Waking.IsSet, "input woke the idle model");
        pump.PullMono(y);
        Require(filter.Waking.Wait(2000), "USB first read did not start reload");
        // Callbacks can still enqueue and disconnect while loading. No audio
        // from the first reader should survive into the second one.
        for (int i = 0; i < 50; i++) pump.Push(x);
        Require(pump.Status().error == null, "slow startup overflowed the capture queue");
        pump.PauseOutput();
        pump.PullMono(y);
        Require(y.All(v => v == 0), "output while reloading");
        Array.Fill(x, -.25f);
        for (int j = 0; j < 4; j++) pump.Push(x);
        filter.Ready.Set();
        if (failOnResume)
        {
            Require(SpinWait.SpinUntil(() => pump.Status().error is InvalidOperationException, 2000), "reload failure lost");
            Array.Fill(y, 1f);
            pump.PullMono(y);
            Require(filter.Calls == 0 && y.All(v => v == 0), "audio escaped on reload failure");
            return;
        }
        Require(SpinWait.SpinUntil(() => pump.Status().queuedMs == 40, 2000), "no output after reload");
        pump.PullMono(y);
        Require(y.All(v => v == -.25f) && filter.Calls == 4 && filter.Resumes == 1, "stale audio after standby");
        pump.PauseOutput();
        Require(SpinWait.SpinUntil(() => Volatile.Read(ref filter.Suspends) == 2, 2000), "second standby");
    }

    public static void Run(float[] input)
    {
        Demand();
        // Many small packets may arrive between two wakeups. Test the
        // exact boundary and a single packet completing multiple blocks.
        foreach (int block in new[] { 1920, 3840, 7680 })
        {
            using var filter = new HalfLevel(block: block);
            using var pump = new AudioPump(filter, 1, 1);
            var packets = new float[block * 3];
            for (int offset = 0; offset < block - 480; offset += 480)
                pump.Push(packets.AsSpan(offset, 480));
            pump.Push(packets.AsSpan(block - 480, 479));
            Require(filter.Calls == 0, "incomplete block");
            pump.Push(packets.AsSpan(block - 1, 1));
            Require(SpinWait.SpinUntil(() => pump.Status().queuedMs == block / 48, 2000), "final sample wake");
            pump.Push(packets.AsSpan(block));
            Require(SpinWait.SpinUntil(() => Volatile.Read(ref filter.Calls) == 3, 2000), "multi-block wake");
            Require(pump.Status().error == null, "packetized input");
        }
        Console.WriteLine("Partial packets, final-sample wake and multi-block bursts OK");
        try
        {
            using var bad = AudioPump.Start(() => throw new InvalidDataException("missing model"),
                _ => { }, DspMode.Auto, true);
            throw new Exception("startup failure lost");
        }
        catch (InvalidDataException) { }
        LongPause(false);
        LongPause(true);
        Console.WriteLine("USB standby, reconnect during reload and fail-closed recovery OK");
        var y = new float[960];
        using (var filter = new HalfLevel())
        using (var pump = new AudioPump(filter, 1, 1))
        {
            pump.Push(input.AsSpan(0, 240));
            pump.PullStereo(y);
            Require(y.All(x => x == 0), "startup silence");
            pump.Push(input.AsSpan(240, 1680));
            for (int j = 0; j < 27; j++)
            {
                Require(SpinWait.SpinUntil(() => Volatile.Read(ref filter.Calls) >= j + 4, 2000), "worker lag");
                pump.PullStereo(y);
                for (int i = 0; i < 480; i++)
                    Require(y[i*2] == y[i*2+1] && y[i*2] == .5f * input[480*j+i], "stereo routing");
                pump.Push(input.AsSpan(480*(j+4), 480));
            }
            pump.Silence();
            pump.PullStereo(y);
            Require(y.All(x => x == 0), "stop silence");
        }
        // The previous 100 ms capture queue stopped immediately on this
        // burst. The worker should drain 150 ms of filtered samples in order.
        using (var filter = new HalfLevel())
        using (var pump = new AudioPump(filter, 1, 1))
        {
            pump.Push(input.AsSpan(0, 7200));
            Require(SpinWait.SpinUntil(() => pump.Status().queuedMs == 150, 2000), "short stall");
            for (int j = 0; j < 15; j++)
            {
                pump.PullStereo(y);
                Require(y[0] == .5f * input[j*480] && y[^1] == .5f * input[(j+1)*480-1], "burst order");
            }
            var status = pump.Status();
            Require(status.error == null && status.gaps == 0 && status.queuedMs == 0, "burst drained");
        }
        foreach (string mode in new[] { "exception", "overflow", "invalid" })
        {
            using var filter = new HalfLevel(mode == "exception");
            using var pump = new AudioPump(filter, 1, 1);
            if (mode == "invalid") pump.Push([float.NaN]);
            else pump.Push(input.AsSpan(0, mode == "overflow" ? 9601 : 480));
            Require(SpinWait.SpinUntil(() => pump.Status().error != null, 2000), mode);
            Array.Fill(y, 1);
            pump.PullStereo(y);
            Require(y.All(x => x == 0), "silence on " + mode);
        }
        Console.WriteLine("Worker, stereo FIFO wrap, overload, stop and error silence OK");
    }

    // Same FIR coefficients, block and history as the SSE2 path.
    private static void Scalar(float[] input, float[] output, float[] history)
    {
        var taps = Converter3.LowPass;
        input.CopyTo(history, taps.Length - 1);
        for (int i = 0; i < output.Length; i++)
        {
            float v = 0;
            for (int j = 0; j < taps.Length; j++) v += taps[j] * history[2+3*i+j];
            output[i] = v;
        }
        Array.Copy(history, input.Length, history, 0, taps.Length - 1);
    }

    public static void Benchmark(float[] signal)
    {
        var x = signal[..1920];
        float[] a = new float[640], b = new float[640], h = new float[x.Length + Converter3.LowPass.Length - 1];
        var model = new Converter3(x.Length, Dsp.Get());
        for (int i = 0; i < 300; ++i) { Scalar(x,a,h); model.Down(x,b); }
        Require(a.Zip(b).All(p=>Math.Abs(p.First-p.Second) < 2e-7), "FIR vs scalar");
        static double Us(Action run)
        {
            double[] values = new double[5];
            for (int i = 0; i < values.Length; i++)
            {
                var watch = Stopwatch.StartNew();
                for (int j = 0; j < 600; j++) run();
                values[i] = watch.Elapsed.TotalMicroseconds / 600;
            }
            Array.Sort(values);
            return values[2];
        }
        double scalar = Us(() => Scalar(x,a,h)), asm = Us(() => model.Down(x,b));
        Console.WriteLine($"FIR 48 -> 16 kHz, 40 ms block: scalar C# {scalar:F2} us, {Dsp.Get().Mode} {asm:F2} us, ratio {scalar/asm:F2}x");
    }
}
