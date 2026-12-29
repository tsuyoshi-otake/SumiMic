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
    bool Compare = true);
internal record Update(string Status, string Text, float Input = 0, float Output = 0,
    double TimeMs = 0, int Gaps = 0, bool Sending = false, float CorrectionDb = 0,
    int QueuedMs = 0, int BudgetMs = 0);
internal interface IAudio
{
    UsbIdentity? Identity { get; }
    string? ConnectedMic { get; }
    void SetIdentity(UsbIdentity? identity);
    Endpoints List();
    float[]? Run(Request request, Action<Update> report, CancellationToken stop);
}

internal sealed class WindowsAudio : IAudio, IDisposable
{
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
        var identity = Identity ?? throw new InvalidOperationException("接続手順で USB ID を設定してください。");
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

    private static IFilter Load(Request request)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "models");
        if (!request.Isolate && request.ReduceNoise) return new DpdfNet(path, request.Processing);
        if (!request.Isolate) throw new InvalidOperationException("ノイズ除去モードを選んでください。");
        var voice = request.Voice ?? throw new InvalidOperationException("先に声を登録してください。");
        return request.ReduceNoise
            ? new CombinedFilter(path, voice, request.BlockMs, request.Processing, request.Separation)
            : new VoxLock(path, voice, request.BlockMs, mode: request.Processing, separation: request.Separation);
    }

    public float[]? Run(Request r, Action<Update> report, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        using var manager = new MMDeviceEnumerator();
        // Advertise a silent recording endpoint before Teams enumerates devices.
        // No capture device, model or audio pump is opened by this job.
        if (r.Job == Job.Connect)
        {
            if (r.OutputId != UsbAudio.Id) throw new InvalidOperationException("仮想マイクを選択してください。");
            OpenMic(manager, report, stop);
            return null;
        }
        using var mic = manager.GetDevice(r.InputId);
        if (mic.DataFlow != DataFlow.Capture || Cable(mic) || UsbAudio.IsMic(mic, Identity))
            throw new InvalidOperationException("入力には実際のマイクを選択してください。");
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

        report(new("準備中", "端末内でモデルを読み込んでいます。"));
        if (r.Job == Job.Test)
        {
            using var speaker = manager.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            if (Cable(speaker)) throw new InvalidOperationException("試聴するには、Windows の既定の出力をヘッドホンに変更してください。");
            Preview(r, Load, y => Record(mic, y, false, report, stop),
                y => Play(speaker, y, r.Processing, stop), report, stop);
            return null;
        }
        using var filter = Load(r);
        WarmUp(filter, r, stop);
        if (r.OutputId == UsbAudio.Id)
        {
            var local = OpenMic(manager, report, stop);
            Stream(mic, null, local, filter, r, report, stop, _endpoint);
            return null;
        }
        if (r.OutputId == null) throw new InvalidOperationException("出力先を選択してください。");
        using var cable = manager.GetDevice(r.OutputId);
        // Never substitute a system speaker if the cable disappears.
        if (cable.DataFlow != DataFlow.Render || !Cable(cable))
            throw new InvalidOperationException("VB-CABLE を再選択してください。");
        Stream(mic, cable, null, filter, r, report, stop);
        return null;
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

    private static void Stream(MMDevice mic, MMDevice? cable, LocalMic? local, IFilter filter,
        Request r, Action<Update> report, CancellationToken stop, string? target = null)
    {
        using var pump = new AudioPump(filter, r.Strength, r.Gain, r.AutoLevel, r.Processing, onDemand: local != null);
        using var render = cable == null ? null : Player(cable);
        using var capture = Capture(mic);
        string hint = local != null ? $"Discord / Teams のマイクに「{target}」を選んでください。"
            : "Discord / Teams のマイクに CABLE Output を選んでください。";
        var ended = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        capture.DataAvailable += (_, e) => pump.Push(MemoryMarshal.Cast<byte,float>(e.Buffer.AsSpan(0,e.BytesRecorded)));
        capture.RecordingStopped += (_, e) =>
            ended.TrySetResult(e.Exception ?? new IOException("マイクが切断されました。"));
        if (render != null)
        {
            render.PlaybackStopped += (_, e) =>
                ended.TrySetResult(e.Exception ?? new IOException("VB-CABLE が切断されました。"));
            render.Init(new Sink(pump));
        }
        try
        {
            stop.ThrowIfCancellationRequested();
            local?.SetSource(pump);
            render?.Play();
            capture.StartRecording();
            while (!stop.WaitHandle.WaitOne(75))
            {
                if (ended.Task.IsCompleted) throw ended.Task.Result;
                if (local != null && !local.Connected)
                    throw new IOException("SumiMic 仮想マイクが切断されました。送信を再開してください。");
                (pump.Strength, pump.Gain, pump.AutoLevel) = r.Levels();
                var s = pump.Status();
                if (s.error != null) throw s.error;
                int budget = filter.BlockSamples / 48;
                report(new("送信中", pump.WaitingForReader
                    ? "仮想マイクの使用待ちです。Discord / Teams で選ぶと自動で音声処理を開始します。"
                    : s.ms > budget * .93
                    ? "処理負荷が高くなっています。音切れが続くと送信を停止します。"
                    : hint,
                    s.input, s.output, s.ms, s.gaps, true, s.correction, s.queuedMs, budget));
            }
        }
        finally
        {
            local?.SetSource(null);
            pump.Silence();
            capture.StopRecording();
            render?.Stop();
        }
    }

    private sealed class Sink(AudioPump pump) : IWaveProvider
    {
        public WaveFormat WaveFormat => OutputFormat;
        public int Read(byte[] buffer, int offset, int count)
        {
            pump.PullStereo(MemoryMarshal.Cast<byte, float>(buffer.AsSpan(offset, count)));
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
        capture.RecordingStopped += (_, e) => ended.TrySetResult(e.Exception ?? new IOException("録音が中断されました。"));
        var timer = Stopwatch.StartNew();
        capture.StartRecording();
        while (!ended.Task.IsCompleted)
        {
            stop.ThrowIfCancellationRequested();
            if (timer.Elapsed.TotalSeconds > 9) throw new TimeoutException("音声が届きません。マイクの接続とアクセス許可を確認してください。");
            double left = (limit - Volatile.Read(ref pos)) / (double)Rate;
            report(new(voice ? "声を登録中" : "試聴用に録音中",
                $"あと {left:F1} 秒　「今日はいい天気です。マイクのテストをしています。」", Volatile.Read(ref peak)));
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
                    string label = !compare ? "処理後の音声" : pass == 0 ? "① 標準"
                        : r.Separation == VoiceSeparation.MultiTalker ? "② 多人数AI" : "② 従来の重なり対策";
                    long start = Stopwatch.GetTimestamp();
                    for (int i = 0; i < y.Length; i += n)
                    {
                        stop.ThrowIfCancellationRequested();
                        if (i % (Rate / 5) == 0)
                            report(new("処理中", $"{label}　{i * 100 / y.Length}%"));
                        filter.Process(y.AsSpan(i,n), y.AsSpan(i,n), r.Strength, r.Gain, r.AutoLevel);
                    }
                    double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds * n / y.Length;
                    stop.ThrowIfCancellationRequested();
                    report(new("試聴中", $"{label}　平均 {ms:F1} ms / {n/48} ms", TimeMs: ms));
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
            if (Environment.TickCount64 - clock > 9000) throw new TimeoutException("再生先を確認してください。");
        stop.ThrowIfCancellationRequested();
        if (ended.Task.Result is Exception ex) throw ex;
    }
}
