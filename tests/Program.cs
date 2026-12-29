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

var random = new Random(142);
float[] Noise(int count) => Enumerable.Range(0, count).Select(_ => .2f * random.NextSingle() - .1f).ToArray();

var stft = new Stft();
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
var watch = Stopwatch.StartNew();
for (int t = 0; t < 5000; t++)
{
    stft.Analyze(signal.AsSpan(0, 960), spectrum);
    stft.Synthesize(spectrum, output);
}
Console.WriteLine($"SSE2 FFT + inverse + overlap {watch.Elapsed.TotalMicroseconds/5000:F2} us/hop");
var clip = new float[] { 1.2f, -.5f, float.NaN, -.25f };
float peak = Dsp.Mix(clip, new float[4], 1, 0);
Require(peak == .985f && clip[2] == 0, "clip and peak");

var down = new Converter3(signal.Length);
var lo = new float[signal.Length/3];
down.Down(signal, lo);
var hi = new float[signal.Length];
new Converter3(signal.Length).Up(lo, hi);
var chunkDown = new Converter3(480);
var chunkUp = new Converter3(480);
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
new Converter3(48000).Down(tone, dec);
Require(dec.Skip(50).Max(Math.Abs) < .001, "anti-alias");
try { VoiceSample.Prepare(new float[VoiceSample.Count]); throw new Exception("accepted silence"); }
catch (InvalidDataException) { }
Require(VoiceSample.Prepare(Noise(VoiceSample.Count)).Length == 48000, "voice length");
Console.WriteLine("FFT vs DFT, STFT, clipping, resampling and enrollment OK");
StreamChecks.Run(signal);
StreamChecks.Benchmark(signal);
if (args.Length == 0) return;
string folder = args[0];
string? data = args.Length >= 2 ? args[1] : null;
using (var net = new DpdfNet(folder))
{
    var input = data == null ? Noise(480*50) : Read(Path.Combine(data,"keys48.f32"));
    var y = new float[input.Length];
    watch.Restart();
    for (int i = 0; i < y.Length; i += 480)
        net.Process(input.AsSpan(i,480), y.AsSpan(i,480), 1, 1);
    Console.WriteLine($"DPDFNet2 {watch.Elapsed.TotalMilliseconds*480/y.Length:F2} ms/10ms");
    Require(y.All(float.IsFinite), "DPDF finite");
    if (data != null)
    {
        var snr = Snr(Read(Path.Combine(data,"dpdf.f32")), y.AsSpan(480));
        Console.WriteLine($"DPDFNet2 vs reference SNR {snr:F1} dB");
        Require(snr > 65, "DPDF reference");
    }
    for (int i = 0; i < 480*8; i += 480)
    {
        net.Process(input.AsSpan(i,480), output, 0, 1);
        if (i >= 2400) Require(output.AsSpan().SequenceEqual(input.AsSpan(i-2400,480)), "dry sync");
    }
}
float[] voice = data == null ? Noise(48000) : Read(Path.Combine(data,"voice.f32"));
foreach (int block in new[] {640,1280})
{
    using var net = new VoxStream(folder, voice, block, 1);
    var x = data == null ? Noise(block*3) : Read(Path.Combine(data, "talk16.f32"));
    var y = new float[x.Length];
    watch.Restart();
    for (int i = 0; i < y.Length; i += block)
        net.Process(x.AsSpan(i,block), y.AsSpan(i,block));
    Console.WriteLine($"VoxLock {watch.Elapsed.TotalMilliseconds*block/y.Length:F2} ms/{block/16}ms");
    Require(y.All(float.IsFinite) && y.Take(384).All(v=>v==0), "VoxLock leading delay");
    if (data != null)
    {
        var snr = Snr(Read(Path.Combine(data,"vox.f32")).AsSpan(0, y.Length - 384), y.AsSpan(384));
        Console.WriteLine($"VoxLock vs reference SNR {snr:F1} dB");
        Require(snr > (block == 640 ? 65 : 20), "VoxLock reference");
    }
}
using (var net = new VoxLock(folder, voice))
{
    int size = net.BlockSamples;
    var x = data == null ? Noise(size*3) : Read(Path.Combine(data, "talk48.f32"));
    var y = new float[x.Length];
    for (int i = 0; i < x.Length; i += size)
        net.Process(x.AsSpan(i,size), y.AsSpan(i,size), 0, 1);
    Require(y.All(float.IsFinite) && y.Take(1152).All(v=>v==0), "VoxLock routing");
    if (data != null)
    {
        float[] target = Read(Path.Combine(data,"target48.f32"));
        double best = Enumerable.Range(1236,20).Max(d=>Snr(target.AsSpan(0,target.Length-d), y.AsSpan(d)));
        Console.WriteLine($"Voice through 48k I/O vs target {best:F1} dB");
        Require(best > 6, "did not isolate the target");
    }
}
Console.WriteLine("ONNX checks OK");
