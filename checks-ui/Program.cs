using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SumiMic;
using SumiMic.Core;
using System.Runtime.InteropServices;

if (args is ["--check-setup", var file])
{
    DriverSetupChecks.Run(Path.GetFullPath(file));
    return;
}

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
if (args is ["--memory", var folder, var mode])
{
    Shot("memory-ui");
    MemoryChecks.Run(folder, mode);
    GC.KeepAlive(w);
    w.Close();
    return;
}
Assert(UsbAudio.IsMic("マイク (SumiMic)") && !UsbAudio.IsMic("USB Mic"), "exclude SumiMic capture");
// Deliberately non-default mock values exercise both bytes in both words.
var mockId = UsbIdentity.Parse("ab12:cd34")!;
Assert(UsbAudio.IsInstance(@"USB\VID_AB12&PID_CD34\SUMIMIC0001", mockId) &&
    !UsbAudio.IsInstance(@"USB\VID_AB12&PID_CD34\anotherdevice", mockId) &&
    !UsbAudio.IsInstance(@"USB\VID_AB12&PID_0034\SUMIMIC0001", mockId), "endpoint ID and serial");
Assert(UsbAudio.Route(true, null).NeedsSetup && UsbAudio.Route(false, mockId).NeedsSetup,
    "require both the driver and an explicit ID");
var editor = new UsbIdEditor(io);
void Press(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
editor.Vid.Text = "ab12";
editor.Pid.Text = "GGGG";
Press(editor.Save);
Assert(io.Identity == null, "invalid ID not saved");
editor.Pid.Text = "cd34";
Press(editor.Save);
Assert(io.Identity == mockId && editor.Pid.Text == "CD34", "save ID");
Press(editor.Clear);
Assert(io.Identity == null && editor.Vid.Text == "", "clear ID");
var source = new WindowsAudio.PreviewSource([.25f, -.5f, .75f], Dsp.Get());
var block = new byte[32];
Assert(source.Read(block, 4, 16) == 16 && source.Read(block, 20, 12) == 8 && source.Read(block, 0, 8) == 0,
    "bounded preview read");
Assert(MemoryMarshal.Cast<byte, float>(block.AsSpan()).SequenceEqual(
    (ReadOnlySpan<float>)[0,.25f,.25f,-.5f,-.5f,.75f,.75f,0]), "preview audio");
using (var link = new LocalMic(mockId))
{
    var cmd = UsbAudio.Command(link);
    Assert(!cmd.UseShellExecute && cmd.ArgumentList.SequenceEqual(new[] {"--tcp-port",link.Port.ToString(),
        "attach","-r","127.0.0.1","-b",link.BusId,"--once","--terse"}), "local USBip attach");
}
Assert(start.Content?.ToString() == "仮想マイクの準備" && Find<TextBlock>("DiscordHint").Text!.Contains("USBip"), "driver setup");
Shot("setup");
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
io.Installed = true;
Click("Refresh");
Until(() => preview.IsEnabled);
Assert(start.Content?.ToString() == "仮想マイクの準備", "missing ID must not start a device");
io.SetIdentity(mockId);
Click("Refresh");
Until(() => preview.IsEnabled);
var routes = Find<ComboBox>("Cable");
Assert(routes.SelectedIndex == 0 && routes.SelectedItem is Device {Id: UsbAudio.Id, NeedsSetup:false}, "virtual mic");
Assert(Find<TextBlock>("DiscordHint").Text!.Contains("Teams") && Find<TextBlock>("DiscordHint").Text!.Contains("SumiMic"), "Teams instructions");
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
Assert(io.Last is {Job: Job.Stream, Isolate: true, BlockMs: 80, Voice.Length:48000, OutputId:UsbAudio.Id}, "voice stream");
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
io.Cable = true;
Click("Refresh");
Until(() => preview.IsEnabled);
routes.SelectedIndex = 1;
Assert(Find<TextBlock>("DiscordHint").Text!.Contains("CABLE Output"), "optional VB route");
Click("Start");
Until(() => Find<TextBlock>("StateLabel").Text == "送信中");
Assert(io.Last is {Isolate:false, Voice:null, Processing:DspMode.Auto, OutputId:"vb"}, "noise stream");
w.Close();
Until(() => !w.IsVisible);
Console.WriteLine("UI DSP selection, automatic levels, routing, offline preview, enrollment, levels, cancel, close OK");

sealed class FakeAudio : IAudio
{
    public bool Cable, Installed;
    public UsbIdentity? Identity { get; private set; }
    public void SetIdentity(UsbIdentity? identity) => Identity = identity;
    public Request? Last;
    public Endpoints List() => new([new("webcam", "Webcam"), new("mic","マイク (USB Audio Device)")],
        [UsbAudio.Route(Installed, Identity),
            ..(Cable ? new Device[] {new("vb","CABLE Input (VB-Audio Virtual Cable)")} : [])], "mic");
    public float[]? Run(Request r, Action<Update> report, CancellationToken stop)
    {
        Last = r;
        if (r.Job == Job.Enroll) return Enumerable.Repeat(.12f, 48000).ToArray();
        if (r.Job == Job.Test) report(new("試聴中", "", TimeMs: 12));
        if (r.Job == Job.Stream)
        {
            report(new("送信中", "Discord / Teams のマイクに SumiMic を選んでください。", .29f,.13f, 48.5,0,true,3.2f,65,r.Isolate ? r.BlockMs : 10));
            stop.WaitHandle.WaitOne();
        }
        return null;
    }
}
