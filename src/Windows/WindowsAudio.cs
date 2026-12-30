using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using SumiMic.Core;

namespace SumiMic;

internal record Device(string Id, string Name, bool NeedsSetup = false)
{
    public override string ToString() => Name;
}
internal record Endpoints(Device[] Inputs, Device[] Outputs, string? Preferred);
internal enum Job { Connect, Enroll, Test, Stream }
internal record Request(Job Job, string InputId, string? OutputId, bool Isolate,
    float[]? Voice, int BlockMs, float Strength, float Gain, bool AutoLevel,
    Func<(float strength, float gain, bool autoLevel)> Levels,
    DspMode Processing = DspMode.Auto, bool ReduceNoise = false, VoiceSeparation Separation = VoiceSeparation.Standard,
    bool Compare = true, LiveStream? Live = null, bool UseGpu = false, GpuAdapter? Adapter = null)
{
    internal bool Unfiltered => !Isolate && !ReduceNoise;
}
internal record Update(string Status, string Text, float Input = 0, float Output = 0,
    double TimeMs = 0, int Gaps = 0, bool Sending = false, float CorrectionDb = 0,
    int QueuedMs = 0, int BudgetMs = 0, Request? Applied = null, VoiceEngine Engine = VoiceEngine.Cpu)
{
    internal string DisplayStatus => Engine switch
    {
        VoiceEngine.DirectML => Status + Tr("GpuSuffix"),
        VoiceEngine.VoiceGpuOnly or VoiceEngine.NoiseGpuOnly => Status + Tr("GpuSuffix") + " + CPU",
        VoiceEngine.CpuFallback or VoiceEngine.CpuOverBudget => Status + Tr("CpuSuffix"),
        _ => Status
    };

    internal string Detail => Engine switch
    {
        VoiceEngine.VoiceGpuOnly => "VoxLock (GPU) · DPDFNet2 (CPU)　" + Text,
        VoiceEngine.NoiseGpuOnly => "VoxLock (CPU) · DPDFNet2 (GPU)　" + Text,
        VoiceEngine.CpuFallback => Tr("GpuUnavailable") + " " + Text,
        VoiceEngine.CpuOverBudget => Tr("GpuSlow") + " " + Text,
        _ => Text
    };
}
internal interface IAudio
{
    GpuOptions Gpus(bool? enabled = null);
    UsbIdentity? Identity { get; }
    string? ConnectedMic { get; }
    void SetIdentity(UsbIdentity? identity);
    Endpoints List();
    float[]? Run(Request request, Action<Update> report, CancellationToken stop);
}

internal sealed class WindowsAudio : IAudio, IDisposable
{
    public GpuOptions Gpus(bool? enabled = null) => DesktopSettings.ReadGpu(enabled);
    private LocalMic? _local;
    private string? _endpoint;
    public string? ConnectedMic => _local is { Connected: true } ? _endpoint : null;
    public UsbIdentity? Identity { get; private set; } = UsbAudio.ReadIdentity();

    // The settings dialog is available only while idle. Disconnect the old
    // silent endpoint so it cannot be reused with a different identity.
    public void SetIdentity(UsbIdentity? identity)
    {
        UsbAudio.SaveIdentity(identity);
        if (identity != Identity) Interlocked.Exchange(ref _local, null)?.Dispose();
        Identity = identity;
    }

    public void Dispose() => Interlocked.Exchange(ref _local, null)?.Dispose();

    // Retain the recording endpoint between calls, but only connect a pump
    // during a send. Otherwise the endpoint returns digital silence.
    private LocalMic OpenMic(MMDeviceEnumerator manager, Action<Update> report, CancellationToken stop)
    {
        var identity = Identity ?? throw new InvalidOperationException(Tr("NeedId"));
        if (_local is { Connected: true } active && active.Identity == identity &&
            UsbAudio.Find(manager, identity) is string found)
        {
            _endpoint = found;
            return active;
        }
        _local?.Dispose();
        _local = null;
        var next = new LocalMic(identity);
        try
        {
            _endpoint = UsbAudio.Attach(next, manager, report, stop);
            _local = next;
            return next;
        }
        catch { next.Dispose(); throw; }
    }
    private const int Rate = 48000;
    private static readonly WaveFormat InputFormat = WaveFormat.CreateIeeeFloatWaveFormat(Rate, 1);
    private static readonly WaveFormat OutputFormat = WaveFormat.CreateIeeeFloatWaveFormat(Rate, 2);
    internal static bool IsCable(string name) =>
        name.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase) &&
        name.Contains("Cable", StringComparison.OrdinalIgnoreCase);

    private static bool Cable(MMDevice device) =>
        IsCable(device.FriendlyName) || IsCable(device.DeviceFriendlyName ?? "");

    public Endpoints List()
    {
        using var manager = new MMDeviceEnumerator();
        var inputs = new List<Device>();
        var outputs = new List<Device>();
        string? preferred = null;
        foreach (var d in manager.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
        {
            using (d) if (!Cable(d) && !UsbAudio.IsMic(d, Identity)) inputs.Add(new(d.ID, d.FriendlyName));
        }
        foreach (var d in manager.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (d) if (Cable(d)) outputs.Add(new(d.ID, d.FriendlyName));
        }
        try
        {
            using var mic = manager.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            preferred = mic.ID;
        }
        catch (COMException) { /* No communications endpoint. */ }
        var local = UsbAudio.Route(UsbAudio.Installed, Identity);
        return new(inputs.ToArray(), [local, ..outputs.OrderByDescending(d =>
            d.Name.StartsWith("CABLE Input", StringComparison.OrdinalIgnoreCase))], preferred);
    }

    internal static IFilter Load(Request request) => Load(request, null);

    internal static IFilter Load(Request request, VoiceEnrollment? enrollment)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "models");
        Func<int>? adapter = request.UseGpu ? () => GpuSupport.ResolveIndex(request.Adapter) : null;
        if (!request.Isolate)
        {
            enrollment?.Clear();
            return request.ReduceNoise ? new DpdfNet(path, request.Processing, adapter) : new Passthrough(request.Processing);
        }
        var voice = request.Voice ?? throw new InvalidOperationException(Tr("NeedSample"));
        var speaker = new VoxLock(path, voice, request.BlockMs, 1, request.Processing, request.Separation, enrollment, adapter);
        return request.ReduceNoise ? new CombinedFilter(path, speaker, request.Processing, adapter) : speaker;
    }

    public float[]? Run(Request r, Action<Update> report, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        using var manager = new MMDeviceEnumerator();
        // Advertise a silent recording endpoint before Teams enumerates devices.
        // No capture device, model or audio pump is opened by this job.
        if (r.Job == Job.Connect)
        {
            if (r.OutputId != UsbAudio.Id) throw new InvalidOperationException(Tr("NeedVirtual"));
            OpenMic(manager, report, stop);
            return null;
        }
        if (r.Job == Job.Stream)
        {
            var live = r.Live ?? throw new InvalidOperationException();
            while (!stop.IsCancellationRequested)
            {
                var next = live.Current;
                using var input = OpenInput(manager, next.InputId);
                using var cable = next.OutputId == UsbAudio.Id ? null : OpenCable(manager, next.OutputId);
                var local = cable == null ? OpenMic(manager, report, stop) : null;
                Stream(input, cable, local, live, next, report, stop, _endpoint);
            }
            return null;
        }
        using var mic = OpenInput(manager, r.InputId);
        stop.ThrowIfCancellationRequested();
        if (r.Job == Job.Enroll)
        {
            var audio = new float[VoiceSample.Count];
            try
            {
                Record(mic, audio, true, report, stop);
                stop.ThrowIfCancellationRequested();
                return VoiceSample.Prepare(audio, r.Processing);
            }
            finally { Array.Clear(audio); }
        }

        if (!r.Unfiltered) report(new(Tr("Preparing"), Tr("LoadModel")));
        using var speaker = manager.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        if (Cable(speaker)) throw new InvalidOperationException(Tr("NeedHeadphones"));
        Preview(r, Load, y => Record(mic, y, false, report, stop),
            y => Play(speaker, y, r.Processing, stop), report, stop);
        return null;
    }

    private MMDevice OpenInput(MMDeviceEnumerator manager, string id)
    {
        var mic = manager.GetDevice(id);
        if (mic.DataFlow == DataFlow.Capture && !Cable(mic) && !UsbAudio.IsMic(mic, Identity)) return mic;
        mic.Dispose();
        throw new InvalidOperationException(Tr("PhysicalMic"));
    }

    private static MMDevice OpenCable(MMDeviceEnumerator manager, string? id)
    {
        if (id == null) throw new InvalidOperationException(Tr("NeedOutput"));
        var cable = manager.GetDevice(id);
        // Never substitute a system speaker if the cable disappears.
        if (cable.DataFlow == DataFlow.Render && Cable(cable)) return cable;
        cable.Dispose();
        throw new InvalidOperationException(Tr("ReselectCable"));
    }

    private static void WarmUp(IFilter filter, Request r, CancellationToken stop)
    {
        // Run both the first-block and steady-state paths before opening WASAPI.
        // JIT, lazy native initialization and the first model run then consume
        // no capture queue space. The silent prefix never reaches either sink.
        var silence = new float[filter.BlockSamples];
        var discard = new float[filter.BlockSamples];
        for (int i = 0; i < 2; i++)
        {
            stop.ThrowIfCancellationRequested();
            filter.Process(silence, discard, r.Strength, r.Gain, r.AutoLevel);
        }
        stop.ThrowIfCancellationRequested();
    }

    private static WasapiCapture Capture(MMDevice mic) =>
        new(mic, true, 30) { WaveFormat = InputFormat, ShareMode = AudioClientShareMode.Shared };
    private static WasapiOut Player(MMDevice output) =>
        new(output, AudioClientShareMode.Shared, true, 30);

    private static void Stream(MMDevice mic, MMDevice? cable, LocalMic? local, LiveStream live,
        Request devices, Action<Update> report, CancellationToken stop, string? target = null)
    {
        using var render = cable == null ? null : Player(cable);
        using var capture = Capture(mic);
        var ended = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        capture.DataAvailable += (_, e) => live.Push(MemoryMarshal.Cast<byte,float>(e.Buffer.AsSpan(0,e.BytesRecorded)));
        capture.RecordingStopped += (_, e) =>
            ended.TrySetResult(e.Exception ?? new IOException(Tr("MicLost")));
        if (render != null)
        {
            render.PlaybackStopped += (_, e) =>
                ended.TrySetResult(e.Exception ?? new IOException(Tr("CableLost")));
            render.Init(new Sink(live));
        }
        bool capturing = false;
        try
        {
            RunFilters(live, devices, () =>
            {
                render?.Play();
                capture.StartRecording();
                capturing = true;
            }, ended.Task, local, target, report, stop);
        }
        finally
        {
            if (capturing) capture.StopRecording();
            render?.Stop();
        }
    }

    internal static void RunFilters(LiveStream live, Request devices, Action startDevices, Task<Exception> ended,
        LocalMic? local, string? target, Action<Update> report, CancellationToken stop)
    {
        WaitHandle[] signals = [stop.WaitHandle, live.Changed];
        bool started = false;
        using var enrollment = new VoiceEnrollment();
        while (!stop.IsCancellationRequested)
        {
            Request r = live.Current;
            // Keep both WASAPI clients open for all processing changes.
            // Only an explicit device change needs to reopen the route.
            if (devices.InputId != r.InputId || devices.OutputId != r.OutputId) return;
            if (ended.IsCompleted) throw ended.Result;
            using var pump = AudioPump.Start(() => Load(r, enrollment), f => WarmUp(f, r, stop),
                r.Processing, onDemand: local != null);
            if (!ReferenceEquals(r, live.Current)) continue;
            (pump.Strength, pump.Gain, pump.AutoLevel) = r.Levels();
            if (!live.Attach(r, pump)) continue;
            try
            {
                stop.ThrowIfCancellationRequested();
                local?.SetSource(pump);
                if (!started)
                {
                    startDevices();
                    started = true;
                }
                int budget = pump.BlockMs;
                while (WaitHandle.WaitAny(signals, 75) == WaitHandle.WaitTimeout)
                {
                    if (ended.IsCompleted) throw ended.Result;
                    if (local != null && !local.Connected)
                        throw new IOException(Tr("VirtualLost"));
                    (pump.Strength, pump.Gain, pump.AutoLevel) = r.Levels();
                    var s = pump.Status();
                    if (s.error != null) throw s.error;
                    report(new(Tr("Live"), pump.WaitingForReader
                        ? Tr("Waiting")
                        : s.ms > budget * .93
                        ? Tr("LoadWarning")
                        : r.Unfiltered ? Tr("LiveRawHint")
                        : local != null ? Tr("ChooseChat", target) : Tr("ChooseCable"),
                        s.input, s.output, s.ms, s.gaps, true, s.correction, s.queuedMs, budget, r, pump.Engine));
                }
            }
            finally
            {
                live.Detach();
                local?.SetSource(null);
            }
            // Dispose the old worker and weights before loading any replacement.
        }
    }

    private sealed class Sink(LiveStream live) : IWaveProvider
    {
        public WaveFormat WaveFormat => OutputFormat;
        public int Read(byte[] buffer, int offset, int count)
        {
            live.PullStereo(MemoryMarshal.Cast<byte, float>(buffer.AsSpan(offset, count)));
            return count;
        }
    }

    private static void Record(MMDevice mic, float[] dest, bool voice, Action<Update> report, CancellationToken stop)
    {
        using var capture = Capture(mic);
        var ended = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        int pos = 0;
        int limit = VoiceSample.Count;
        float peak = 0;
        capture.DataAvailable += (_, e) =>
        {
            var samples = MemoryMarshal.Cast<byte,float>(e.Buffer.AsSpan(0, e.BytesRecorded));
            int count = Math.Min(limit - pos, samples.Length);
            if (count == 0) return;
            samples[..count].CopyTo(dest.AsSpan(pos));
            float p = 0;
            for (int i = 0; i < count; i++) p = Math.Max(p, Math.Abs(samples[i]));
            Volatile.Write(ref peak, p);
            Volatile.Write(ref pos, pos + count);
            if (pos == limit) ended.TrySetResult(null);
        };
        capture.RecordingStopped += (_, e) => ended.TrySetResult(e.Exception ?? new IOException(Tr("RecordStopped")));
        var timer = Stopwatch.StartNew();
        capture.StartRecording();
        while (!ended.Task.IsCompleted)
        {
            stop.ThrowIfCancellationRequested();
            if (timer.Elapsed.TotalSeconds > 9) throw new TimeoutException(Tr("NoAudio"));
            double left = (limit - Volatile.Read(ref pos)) / (double)Rate;
            report(new(voice ? Tr("Registering") : Tr("RecordingPreview"),
                Tr("Countdown", left), Volatile.Read(ref peak)));
            stop.WaitHandle.WaitOne(65);
        }
        capture.StopRecording();
        if (ended.Task.Result is Exception ex) throw ex;
    }

    // Expand mono to stereo only when WASAPI asks for it.
    internal sealed class PreviewSource(float[] audio, Dsp dsp) : IWaveProvider
    {
        private int _position;
        public WaveFormat WaveFormat => OutputFormat;
        public int Read(byte[] buffer, int offset, int count)
        {
            int n = Math.Min(count / OutputFormat.BlockAlign, audio.Length - _position);
            int bytes = n * OutputFormat.BlockAlign;
            dsp.Stereo(audio.AsSpan(_position, n), MemoryMarshal.Cast<byte, float>(buffer.AsSpan(offset, bytes)));
            _position += n;
            return bytes;
        }
    }

    // The comparison replays the identical capture, once per setting.
    // Only the offline comparison keeps a second mono buffer. Finish and
    // dispose each model before opening the next one.
    internal static void Preview(Request r, Func<Request, IFilter> load, Action<float[]> record,
        Action<float[]> play, Action<Update> report, CancellationToken stop)
    {
        bool compare = r.Compare && r.Isolate && r.Separation != VoiceSeparation.Standard;
        float[]? replay = null;
        try
        {
            for (int pass = 0; pass < (compare ? 2 : 1); pass++)
            {
                stop.ThrowIfCancellationRequested();
                using var filter = load(compare && pass == 0 ? r with { Separation = VoiceSeparation.Standard } : r);
                WarmUp(filter, r, stop);
                int n = filter.BlockSamples;
                float[] y = replay ?? new float[VoiceSample.Count + 2 * n + 4800 / n * n];
                try
                {
                    if (pass == 0)
                    {
                        record(y);
                        if (compare) replay = y.ToArray();
                    }
                    string label = r.Unfiltered ? Tr("Unfiltered") : !compare ? Tr("Processed") : pass == 0 ? Tr("FirstStandard")
                        : r.Separation == VoiceSeparation.MultiTalker ? Tr("SecondMulti") : Tr("SecondFocus");
                    long start = Stopwatch.GetTimestamp();
                    for (int i = 0; i < y.Length; i += n)
                    {
                        stop.ThrowIfCancellationRequested();
                        if (i % (Rate / 5) == 0)
                            report(new(Tr("Processing"), $"{label}　{i * 100 / y.Length}%", Engine: filter.Engine));
                        filter.Process(y.AsSpan(i,n), y.AsSpan(i,n), r.Strength, r.Gain, r.AutoLevel);
                    }
                    double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds * n / y.Length;
                    stop.ThrowIfCancellationRequested();
                    report(new(Tr("Listening"), Tr("PlaybackMs", label, ms, n/48), TimeMs: ms, Engine: filter.Engine));
                    play(y);
                }
                finally { Array.Clear(y); }
            }
        }
        finally { if (replay != null) Array.Clear(replay); }
    }

    private static void Play(MMDevice speaker, float[] y, DspMode processing, CancellationToken stop)
    {
        var stream = new PreviewSource(y, Dsp.Get(processing));
        using var player = Player(speaker);
        var ended = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        player.PlaybackStopped += (_, e) => ended.TrySetResult(e.Exception);
        player.Init(stream);
        stop.ThrowIfCancellationRequested();
        player.Play();
        long clock = Environment.TickCount64;
        while (!ended.Task.IsCompleted && !stop.WaitHandle.WaitOne(60))
            if (Environment.TickCount64 - clock > 9000) throw new TimeoutException(Tr("CheckOutput"));
        stop.ThrowIfCancellationRequested();
        if (ended.Task.Result is Exception ex) throw ex;
    }
}
