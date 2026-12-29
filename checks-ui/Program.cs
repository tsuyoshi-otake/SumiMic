using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SumiMic;

AppBuilder.Configure<App>().UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithoutStarting();

static void Assert(bool ok, string why)
{
    if (!ok) throw new Exception(why);
}
static void Until(Func<bool> condition)
{
    for (int i = 0; i < 800; i++)
    {
        Dispatcher.UIThread.RunJobs();
        if (condition()) return;
        Thread.Sleep(5);
    }
    throw new TimeoutException("UI did not settle");
}
Assert(WindowsAudio.IsCable("CABLE Input (VB-Audio Virtual Cable)") &&
       !WindowsAudio.IsCable("ヘッドホン (Realtek Audio)") &&
       !WindowsAudio.IsCable("Virtual Cable"), "cable filter");
var io = new FakeAudio();
var w = new MainWindow(io);
T Find<T>(string name) where T : Control => w.FindControl<T>(name)!;
Button B(string name) => Find<Button>(name);
void Click(string name)
{
    Assert(B(name).IsEffectivelyEnabled, name + " disabled");
    B(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
void Shot(string name)
{
    Dispatcher.UIThread.RunJobs();
    Thread.Sleep(65);
    Dispatcher.UIThread.RunJobs();
    using var frame = w.CaptureRenderedFrame();
    Directory.CreateDirectory("build");
    frame!.Save($"build/{name}.png");
}
var start = B("Start");
var preview = B("Preview");
w.Show();
Until(() => preview.IsEnabled);
Assert(!Find<ComboBox>("Cable").IsEnabled && start.Content?.ToString()?.Contains("VB-CABLE") == true, "missing cable");
Click("Preview");
Until(() => preview.IsEnabled);
Assert(Find<TextBlock>("Message").Text!.Contains("CPU"), "slow preview advice");
Assert(io.Last is {Job: Job.Test, OutputId: null, InputId: "mic", Isolate: false}, "offline preview");
io.Cable = true;
Click("Refresh");
Until(() => preview.IsEnabled);
Assert(Find<ComboBox>("Cable").SelectedIndex == 0, "auto select cable");
Shot("screen");
Click("VoiceMode");
Assert(!preview.IsEnabled, "no unenrolled preview");
Click("Enroll");
Until(() => preview.IsEnabled);
Assert(io.Last!.Job == Job.Enroll, "enroll");
Click("Start");
Until(() => Find<TextBlock>("StateLabel").Text == "送信中");
Assert(io.Last is {Job: Job.Stream, Isolate: true, BlockMs: 80, Voice.Length:48000, OutputId:"vb"}, "voice stream");
Assert(!preview.IsEnabled && !B("VoiceMode").IsEnabled && Find<Slider>("Gain").IsEnabled, "lock controls");
Find<Slider>("Gain").Value = 125;
Assert(io.Last.Levels().gain == 1.25f, "live gain");
Shot("voice");
Click("Start");
Until(() => preview.IsEnabled);
var oldVoice = io.Last.Voice!;
Click("Forget");
Assert(!preview.IsEnabled && oldVoice.All(x=>x==0), "forget sample");
Click("NoiseMode");
Click("Start");
Until(() => Find<TextBlock>("StateLabel").Text == "送信中");
Assert(io.Last is {Isolate:false, Voice:null}, "noise stream");
w.Close();
Until(() => !w.IsVisible);
Console.WriteLine("UI routing, offline preview, enrollment, levels, cancel, close OK");

sealed class FakeAudio : IAudio
{
    public bool Cable;
    public Request? Last;
    public Endpoints List() => new([new("webcam", "Webcam"), new("mic","マイク (USB Audio Device)")],
        Cable ? [new("vb","CABLE Input (VB-Audio Virtual Cable)")] : [], "mic");
    public float[]? Run(Request r, Action<Update> report, CancellationToken stop)
    {
        Last = r;
        if (r.Job == Job.Enroll) return Enumerable.Repeat(.12f, 48000).ToArray();
        if (r.Job == Job.Test) report(new("試聴中", "", TimeMs: 12));
        if (r.Job == Job.Stream)
        {
            report(new("送信中", "Discord の入力デバイスに CABLE Output を選んでください。", .29f,.13f, 48.5,0,true));
            stop.WaitHandle.WaitOne();
        }
        return null;
    }
}
