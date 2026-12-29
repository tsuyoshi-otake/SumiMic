using System.Diagnostics;
using SumiMic.Core;

static class StreamChecks
{
    private sealed class HalfLevel(bool fail = false) : IFilter
    {
        public int BlockSamples => 480;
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

    public static void Run(float[] input)
    {
        Demand();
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
