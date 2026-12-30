using System.Diagnostics;
using System.Runtime.InteropServices;
using SumiMic.Core;

static void Require(bool ok, string reason)
{
    if (!ok) throw new Exception(reason);
}

static double Snr(ReadOnlySpan<float> reference, ReadOnlySpan<float> estimate)
{
    double err = 0, sum = 0;
    for (int n = 0; n < reference.Length; n++)
    {
        double x = reference[n], y = estimate[n];
        sum += x * x;
        err += (x - y) * (x - y);
    }
    return 10 * Math.Log10(sum / Math.Max(1e-30, err));
}

static float[] Read(string f) => MemoryMarshal.Cast<byte, float>(File.ReadAllBytes(f)).ToArray();

if (args is ["--gpu" or "--gpu-fallback", var gpuModels, ..] && args.Length <= 3)
{
    GpuChecks.Run(gpuModels, args[0] == "--gpu-fallback", args.Length == 3 ? int.Parse(args[2]) : 0);
    return;
}

if (args is ["--overlap" or "--overlap-agc", var modelFolder, var casesFolder])
{
    OverlapChecks.Render(modelFolder, casesFolder, args[0] == "--overlap-agc");
    return;
}

if (args.Length == 3 && args[0] == "--memory")
{
    MemoryChecks.Run(args[1], args[2]);
    return;
}

if (args is ["--cpu", var models])
{
    InferenceBench.MeasureCpu(models);
    return;
}

if (args.Length >= 2 && args[0] == "--bench")
{
    InferenceBench.Run(args[1], args.Length > 2 ? args[2] : null);
    return;
}

var random = new Random(142);
float[] Noise(int count) => Enumerable.Range(0, count).Select(_ => .2f * random.NextSingle() - .1f).ToArray();

var selected = Dsp.Get();
var stft = new Stft(selected);
float[] signal = Noise(480 * 32), spectrum = new float[962], output = new float[480];
for (int n = 0; n + 960 <= signal.Length; n += 480)
{
    stft.Analyze(signal.AsSpan(n, 960), spectrum);
    if (n == 0)
    {
        for (int j = 0; j <= 480; j++)
        {
            double re = 0, im = 0;
            for (int i = 0; i < 960; i++)
            {
                double s = Math.Sin(Math.PI * (i + .5) / 960);
                double a = signal[i] * Math.Sin(Math.PI * .5 * s * s);
                double angle = -2 * Math.PI * j * i / 960;
                re += a * Math.Cos(angle);
                im += a * Math.Sin(angle);
            }
            Require(Math.Abs(re - spectrum[2*j]) < .00005 && Math.Abs(im - spectrum[2*j+1]) < .00005, $"FFT bin {j}");
        }
    }
    stft.Synthesize(spectrum, output);
    if (n != 0) Require(Snr(signal.AsSpan(n, 480), output) > 110, "STFT reconstruction");
}
SimdChecks.Verify(signal);
LevelChecks.Run();
VoiceQualityChecks.Run();
var clip = new float[] { 1.2f, -.5f, float.NaN, -.25f };
float peak = selected.Mix(clip, new float[4], 1, 0);
Require(peak == .985f && clip[2] == 0, "clip and peak");

var down = new Converter3(signal.Length, selected);
var lo = new float[signal.Length/3];
down.Down(signal, lo);
var hi = new float[signal.Length];
new Converter3(signal.Length, selected).Up(lo, hi);
var chunkDown = new Converter3(480, selected);
var chunkUp = new Converter3(480, selected);
for (int i = 0; i < lo.Length; i += 160)
{
    var l = new float[160];
    chunkDown.Down(signal.AsSpan(i*3,480), l);
    Require(lo.AsSpan(i,160).SequenceEqual(l), "down history");
    chunkUp.Up(l, output);
    Require(hi.AsSpan(i*3,480).SequenceEqual(output), "up history");
}
var tone = Enumerable.Range(0, 48000).Select(i => (float)Math.Sin(2 * Math.PI * 12000 * i / 48000)).ToArray();
var dec = new float[16000];
new Converter3(48000, selected).Down(tone, dec);
Require(dec.Skip(50).Max(Math.Abs) < .001, "anti-alias");
try { VoiceSample.Prepare(new float[VoiceSample.Count]); throw new Exception("accepted silence"); }
catch (InvalidDataException) { }
Require(VoiceSample.Prepare(Noise(VoiceSample.Count)).Length == 48000, "voice length");
Console.WriteLine("FFT vs DFT, STFT, clipping, resampling and enrollment OK");
StreamChecks.Run(signal);
PlayoutChecks.Run();
UsbChecks.Run();
StreamChecks.Benchmark(signal);
SimdChecks.Benchmark(signal);
bool all = args.Contains("--all");
var paths = args.Where(a => a != "--all").ToArray();
if (paths.Length == 0) return;
string folder = paths[0];
string? data = paths.Length >= 2 ? paths[1] : null;
if (data != null) LevelChecks.Speech(Read(Path.Combine(data, "target48.f32")));
var reference = new Dictionary<string,float[]>();
foreach (var mode in all ? SimdChecks.Modes : [selected.Mode])
{
    Console.WriteLine($"Testing {mode} with ONNX");
    var dsp = Dsp.Get(mode);
    // Compare the in-place preview on wide SIMD with separate buffers on SSE2.
    bool inPlace = mode != DspMode.Sse2;
    // Keep synthetic test inputs identical across modes.
    random = new Random(176);
    var watch = new Stopwatch();
    void Compare(string name, float[] y)
    {
        if (reference.TryGetValue(name, out var first)) SimdChecks.Equal(first, y, name);
        else reference.Add(name, y);
    }
    using (var net = new DpdfNet(folder, mode))
    {
        var input = data == null ? Noise(480*50) : Read(Path.Combine(data,"keys48.f32"));
        var y = inPlace ? input.ToArray() : new float[input.Length];
        watch.Restart();
        for (int i = 0; i < y.Length; i += 480)
            net.Process((inPlace ? y : input).AsSpan(i,480), y.AsSpan(i,480), 1, 1);
        Console.WriteLine($"DPDFNet2 {watch.Elapsed.TotalMilliseconds*480/y.Length:F2} ms/10ms");
        Compare("DPDFNet2", y);
        Require(y.All(float.IsFinite), "DPDF finite");
        if (data != null)
        {
            PlayoutChecks.Replay(y);
            var snr = Snr(Read(Path.Combine(data,"dpdf.f32")), y.AsSpan(480));
            Console.WriteLine($"DPDFNet2 vs reference SNR {snr:F1} dB");
            Require(snr > 65, "DPDF reference");
        }
        for (int i = 0; i < 480*8; i += 480)
        {
            net.Process(input.AsSpan(i,480), output, 0, 1);
            if (i >= 2400) Require(output.AsSpan().SequenceEqual(input.AsSpan(i-2400,480)), "dry sync");
        }
        var boosted = new float[480 * 45];
        for (int i = 0; i < boosted.Length; i += 480)
            net.Process(input.AsSpan(i,480), boosted.AsSpan(i,480), 1, 1.2f, true);
        Compare("DPDF with AGC", boosted);
        Require(boosted.Max(Math.Abs) <= .891251, "DPDF AGC peak");
        ((IStreamReset)net).Reset();
        ((IIdleFilter)net).Suspend();
        ((IIdleFilter)net).Resume();
        var resumed = new float[480 * 10];
        for (int i = 0; i < resumed.Length; i += 480)
            net.Process(input.AsSpan(i, 480), resumed.AsSpan(i, 480), 1, 1);
        SimdChecks.Equal(y[..resumed.Length], resumed, "DPDF after USB standby");
    }
    float[] voice = data == null ? Noise(48000) : Read(Path.Combine(data,"voice.f32"));
    foreach (int block in new[] {640,1280,2560})
    {
        using var net = new VoxStream(folder, voice, block, 1, dsp);
        var x = data == null ? Noise(block*3) : Read(Path.Combine(data, "talk16.f32"));
        int valid = x.Length;
        if (valid % block != 0) Array.Resize(ref x, (valid / block + 1) * block);
        var y = new float[x.Length];
        watch.Restart();
        for (int i = 0; i < y.Length; i += block)
            net.Process(x.AsSpan(i,block), y.AsSpan(i,block));
        Console.WriteLine($"VoxLock {watch.Elapsed.TotalMilliseconds*block/y.Length:F2} ms/{block/16}ms");
        Compare($"VoxLock {block}", y);
        Require(y.All(float.IsFinite) && y.Take(384).All(v=>v==0), "VoxLock leading delay");
        if (data != null)
        {
            var snr = Snr(Read(Path.Combine(data,"vox.f32")).AsSpan(0, valid - 384), y.AsSpan(384, valid - 384));
            Console.WriteLine($"VoxLock vs reference SNR {snr:F1} dB");
            Require(snr > (block == 640 ? 65 : 20), "VoxLock reference");
        }
    }
    foreach (int ms in new[] {80,160})
    using (var net = new VoxLock(folder, voice, ms, mode: mode))
    {
        int size = net.BlockSamples;
        var x = data == null ? Noise(size*3) : Read(Path.Combine(data, "talk48.f32"));
        if (x.Length % size != 0) Array.Resize(ref x, (x.Length / size + 1) * size);
        var y = inPlace ? x.ToArray() : new float[x.Length];
        for (int i = 0; i < x.Length; i += size)
            net.Process((inPlace ? y : x).AsSpan(i,size), y.AsSpan(i,size), 0, 1);
        Compare($"VoxLock resampled {ms}", y);
        Require(y.All(float.IsFinite) && y.Take(1152).All(v=>v==0), "VoxLock routing");
        if (data != null)
        {
            float[] target = Read(Path.Combine(data,"target48.f32"));
            int delay = VoxStream.Tail * 3 + Converter3.RoundTripDelay;
            double aligned = Snr(target.AsSpan(0,target.Length-delay), y.AsSpan(delay,target.Length-delay));
            Console.WriteLine($"Voice {ms} ms through 48k I/O vs target {aligned:F1} dB");
            Require(aligned > 6, "did not isolate the target");
        }
        var boosted = new float[size * 3];
        for (int i = 0; i < boosted.Length; i += size)
            net.Process(x.AsSpan(i,size), boosted.AsSpan(i,size), 0, 1.2f, true);
        Compare($"VoxLock with AGC {ms}", boosted);
        Require(boosted.Max(Math.Abs) <= .891251, "VoxLock AGC peak");
    }
    // The optional stage can only reduce a sample. A quiet comparison
    // or an unvoiced profile is allowed to produce identical output.
    {
        var original = voice.ToArray();
        var x = data == null ? Noise(3840 * 3) : Read(Path.Combine(data, "talk48.f32"))[..(3840 * 3)];
        float[] Render(VoiceSeparation separation)
        {
            using var filter = new VoxLock(folder, voice, mode: mode, separation: separation);
            var y = x.ToArray();
            for (int i = 0; i < y.Length; i += filter.BlockSamples)
            {
                var frame = y.AsSpan(i, filter.BlockSamples);
                filter.Process(frame, frame, 1, 1);
            }
            return y;
        }
        var baseline = Render(VoiceSeparation.Standard);
        var focused = Render(VoiceSeparation.Focus);
        var multi = Render(VoiceSeparation.MultiTalker);
        Require(multi.All(float.IsFinite) && multi.Take(1152).All(v => v == 0), "multi-talker routing");
        Require(!multi.SequenceEqual(baseline), "multi-talker model was not selected");
        Compare("VoxLock multi-talker", multi);
        Require(voice.SequenceEqual(original), "overlap focus enrollment");
        for (int i = 0; i < focused.Length; i++)
            Require(Math.Abs(focused[i]) <= Math.Abs(baseline[i]) && focused[i] * baseline[i] >= 0,
                "overlap focus introduced a signal");
        Require(focused.All(float.IsFinite) && focused.Take(1152).All(v => v == 0), "overlap focus routing");
        Compare("VoxLock overlap focus", focused);
        Console.WriteLine("VoxLock overlap focus and unchanged voice profile OK");
    }
    // Compare each combined mode to the explicit chain. This also checks
    // in-place preview, all hop boundaries and applying gain only once.
    foreach (int ms in new[] { 40, 80, 160 })
    foreach (var separation in new[] { ms == 80 ? VoiceSeparation.Standard : VoiceSeparation.Focus, VoiceSeparation.MultiTalker })
    {
        using var combined = new CombinedFilter(folder, voice, ms, mode, separation);
        using var noise = new DpdfNet(folder, mode);
        using var speaker = new VoxLock(folder, voice, ms, mode: mode, separation: separation);
        int n = combined.BlockSamples;
        var input = data == null ? Noise(n * 5) : Read(Path.Combine(data, "talk48.f32"))[..(n * 5)];
        var originalInput = mode == selected.Mode && (ms, separation) is (80, VoiceSeparation.MultiTalker)
            or (40, VoiceSeparation.Focus) ? input.ToArray() : null;
        var expected = new float[n];
        var stage = new float[n];
        for (int i = 0; i < input.Length; i += n)
        {
            var frame = input.AsSpan(i, n);
            float strength = i < n * 3 ? .8f : 0f;
            speaker.Process(frame, stage, 1, 1);
            float expectedPeak = 0;
            for (int j = 0; j < n; j += 480)
                expectedPeak = Math.Max(expectedPeak, noise.Process(stage.AsSpan(j, 480), expected.AsSpan(j, 480),
                    strength, 1.15f, true));
            float combinedPeak = combined.Process(frame, frame, strength, 1.15f, true);
            Require(frame.SequenceEqual(expected) && combined.CorrectionDb == noise.CorrectionDb &&
                combinedPeak == expectedPeak, "combined stages");
        }
        Compare($"Combined {ms} {separation}", input);
        if (originalInput != null)
        {
            // Test both recurrent buffer directions against the fresh pass.
            for (int pass = 0; pass < 2; pass++)
            {
                ((IStreamReset)combined).Reset();
                if (pass == 1)
                {
                    ((IIdleFilter)combined).Suspend();
                    ((IIdleFilter)combined).Resume();
                }
                for (int j = 0; j < input.Length; j += n)
                {
                    combined.Process(originalInput.AsSpan(j, n), stage, j < 3*n ? .8f : 0f, 1.15f, true);
                    Require(input.AsSpan(j, n).SequenceEqual(stage), "stale model history after USB reset");
                }
                combined.Process(originalInput.AsSpan(0, n), stage, .8f, 1.15f, true);
            }
            Console.WriteLine($"Reused {separation} + DPDFNet2 after reset and standby matches fresh inference");
        }
    }
    Console.WriteLine("Combined VoxLock + DPDFNet2 at 40, 80 and 160 ms with one final AGC OK");
}
if (all && SimdChecks.Modes.Length > 1) Console.WriteLine("All supported DSP modes have bit-identical ONNX output");
Console.WriteLine("ONNX checks OK");
