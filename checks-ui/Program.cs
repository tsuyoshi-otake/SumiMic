using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SumiMic;
using SumiMic.Core;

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
    for (int tick = 0; tick < 3; tick++)
    {
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
    }
    using var frame = w.CaptureRenderedFrame();
    Directory.CreateDirectory("build");
    frame!.Save($"build/{name}.png");
}
var start = B("Start");
var preview = B("Preview");
w.Show();
Until(() => preview.IsEnabled);
Assert(!Find<ComboBox>("Cable").IsEnabled && start.Content?.ToString()?.Contains("VB-CABLE") == true, "missing cable");
var picker = Find<ComboBox>("SimdPicker");
var agc = Find<CheckBox>("AutoLevel");
Assert(agc.IsChecked == true, "AGC defaults on");
agc.IsChecked = false;
Assert(picker.SelectedIndex == 0 && picker.SelectedItem!.ToString() == "DSP　" + DspSupport.Name(DspMode.Auto), "auto DSP");
Assert(picker.ItemCount == Enum.GetValues<DspMode>().Count(DspSupport.Supports), "only available modes");
for (int i = 1; i < picker.ItemCount; i++)
{
    picker.SelectedIndex = i;
    Click("Preview");
    Until(() => preview.IsEnabled);
    Assert(!io.Last!.AutoLevel && io.Last.Processing != DspMode.Auto && DspSupport.Supports(io.Last.Processing)
        && picker.SelectedItem!.ToString() == "DSP　" + DspSupport.Name(io.Last.Processing), "selected DSP for preview");
}
picker.SelectedIndex = 0;
agc.IsChecked = true;
Click("Preview");
Until(() => preview.IsEnabled);
Assert(Find<TextBlock>("Message").Text!.Contains("CPU"), "slow preview advice");
Assert(io.Last is {Job: Job.Test, AutoLevel: true, OutputId: null, InputId: "mic", Isolate: false}, "offline preview");
io.Cable = true;
Click("Refresh");
Until(() => preview.IsEnabled);
Assert(Find<ComboBox>("Cable").SelectedIndex == 0, "auto select cable");
Shot("screen");
picker.SelectedIndex = 1;
var expectedChoice = DspSupport.Best;
Click("VoiceMode");
Assert(!preview.IsEnabled, "no unenrolled preview");
Click("Enroll");
Until(() => preview.IsEnabled);
Assert(io.Last!.Job == Job.Enroll && io.Last.Processing == expectedChoice, "enroll");
Click("Start");
Until(() => Find<TextBlock>("StateLabel").Text == "送信中");
Assert(io.Last is {Job: Job.Stream, Isolate: true, BlockMs: 80, Voice.Length:48000, OutputId:"vb"}, "voice stream");
Assert(!picker.IsEnabled && io.Last.Processing == expectedChoice, "DSP locked during stream");
Assert(!preview.IsEnabled && !B("VoiceMode").IsEnabled && Find<Slider>("Gain").IsEnabled, "lock controls");
Assert(Find<TextBlock>("Timing").Text!.Contains("/ 80 ms　再生待ち 65 ms"), "block budget and playback queue");
Assert(agc.IsEnabled && io.Last.AutoLevel && Find<TextBlock>("AutoValue").Text!.Contains("dB"), "live correction");
Shot("voice");
agc.IsChecked = false;
Assert(!io.Last.Levels().autoLevel, "live manual");
agc.IsChecked = true;
Assert(io.Last.Levels().autoLevel, "live automatic");
Find<Slider>("Gain").Value = 125;
Assert(io.Last.Levels().gain == 1.25f, "live gain");
Click("Start");
Until(() => preview.IsEnabled);
var blocks = Find<ComboBox>("Block");
foreach (var (index, ms) in new[] { (1, 40), (2, 160) })
{
    blocks.SelectedIndex = index;
    Click("Preview");
    Until(() => preview.IsEnabled);
    Assert(io.Last is {Job: Job.Test, Isolate: true} && io.Last.BlockMs == ms, "VoxLock block selection");
}
var oldVoice = io.Last.Voice!;
Click("Forget");
Assert(!preview.IsEnabled && oldVoice.All(x=>x==0), "forget sample");
picker.SelectedIndex = 0;
Click("NoiseMode");
Click("Start");
Until(() => Find<TextBlock>("StateLabel").Text == "送信中");
Assert(io.Last is {Isolate:false, Voice:null, Processing:DspMode.Auto}, "noise stream");
w.Close();
Until(() => !w.IsVisible);
Console.WriteLine("UI DSP selection, automatic levels, routing, offline preview, enrollment, levels, cancel, close OK");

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
            report(new("送信中", "Discord の入力デバイスに CABLE Output を選んでください。", .29f,.13f, 48.5,0,true,3.2f,65,r.Isolate ? r.BlockMs : 10));
            stop.WaitHandle.WaitOne();
        }
        return null;
    }
}
