using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SumiMic;
using SumiMic.Core;
using System.Runtime.InteropServices;
using System.Text.Json;

if (args is ["--check-live"])
{
    LiveChecks.Run();
    LiveChecks.Models();
    return;
}
if (args is ["--check-profile", var directory])
{
    ReleaseChecks.WindowsProfile(directory);
    return;
}
if (args is ["--check-latest"])
{
    Console.WriteLine(ReleaseUpdater.Check(default).GetAwaiter().GetResult()?.Name ?? "Current");
    return;
}
ReleaseChecks.Run().GetAwaiter().GetResult();

if (args is ["--check-setup", var file])
{
    DriverSetupChecks.Run(Path.GetFullPath(file));
    return;
}

AppBuilder.Configure<App>().UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithoutStarting();
Localization.Apply("ja");
Assert(Localization.Resolve(null, new("vi-VN")) == "vi" &&
    Localization.Resolve("invalid", new("zh-CN")) == "zh" &&
    Localization.Resolve("", new("it-IT")) == "en" &&
    Localization.Resolve("de", new("fr-FR")) == "de", "system language, fallback and manual selection");

static void Assert(bool ok, string why)
{
    if (!ok) throw new Exception(why);
}
static void AssertFixed(Window window)
{
    Assert(!window.CanResize && !window.CanMaximize, $"fixed size: {window.Title}");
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
var igpu = new GpuAdapter("igpu", "Intel(R) UHD Graphics 630", 101, 0);
var dgpu = new GpuAdapter("dgpu", "NVIDIA GeForce RTX 4060", 202, 2);
Assert(DesktopSettings.ResolveGpu(null, null, () => [igpu, dgpu]).Selected == igpu
    && !DesktopSettings.ResolveGpu(null, null, () => []).Enabled
    && !DesktopSettings.ResolveGpu(false, dgpu.Id, () => throw new Exception("opt-out probed GPU")).Enabled
    && DesktopSettings.ResolveGpu(true, dgpu.Id, () => [igpu]).Selected == null
    && DesktopSettings.ResolveGpu(null, dgpu.Id, () => [dgpu with { Index = 0, Luid = 303 }, igpu]).Selected?.Luid == 303,
    "GPU automatic, opt-out, unavailable and restored after DXGI reordering");
Assert(CombinedFilter.CombinedEngine(VoiceEngine.DirectML, VoiceEngine.CpuFallback) == VoiceEngine.VoiceGpuOnly &&
    CombinedFilter.CombinedEngine(VoiceEngine.CpuOverBudget, VoiceEngine.DirectML) == VoiceEngine.NoiseGpuOnly &&
    CombinedFilter.CombinedEngine(VoiceEngine.DirectML, VoiceEngine.DirectML) == VoiceEngine.DirectML &&
    new Update("", "", Engine: VoiceEngine.NoiseGpuOnly).Detail.Contains("DPDFNet2 (GPU)") &&
    new Update("", "", Engine: VoiceEngine.VoiceGpuOnly).Detail.Contains("VoxLock (GPU)"), "per-filter GPU status");
Assert(WindowsAudio.IsCable("CABLE Input (VB-Audio Virtual Cable)") &&
       !WindowsAudio.IsCable("ヘッドホン (Realtek Audio)") &&
       !WindowsAudio.IsCable("Virtual Cable"), "cable filter");
PreviewChecks.Run();
LiveChecks.Run();
var io = new FakeAudio();
var store = new MemoryVoice();
var w = new MainWindow(io, store);
T Find<T>(string name) where T : Control => w.FindControl<T>(name)!;
Button B(string name) => Find<Button>(name);
void Click(string name)
{
    Assert(B(name).IsEffectivelyEnabled, name + " disabled");
    B(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
void Shot(string name, Window? window = null)
{
    window ??= w;
    for (int tick = 0; tick < 3; tick++)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
    }
    using var frame = window.CaptureRenderedFrame();
    Directory.CreateDirectory("build");
    frame!.Save($"build/{name}.png");
}
var start = B("Start");
var preview = B("Preview");
w.Show();
Until(() => B("Refresh").IsEnabled && Find<ComboBox>("Input").SelectedItem != null);
Assert(w.ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark, "dark by default");
Assert(!preview.IsEnabled && start.Content?.ToString() == "声を4秒登録" &&
    B("VoiceMode").Classes.Contains("chosen") && !B("NoiseMode").Classes.Contains("chosen"), "voice only by default");
Assert(Find<ComboBox>("Separation").SelectedIndex == 0 &&
    Find<TextBlock>("VoiceModel").Text == "VoxLock v2" && Find<TextBlock>("VoiceDescription").Text!.Contains("登録した声") &&
    Find<Grid>("VoiceGuide").IsVisible && !Find<Grid>("NoiseGuide").IsVisible, "standard explanation before enrollment");
AssertFixed(w);
Assert(w.CanMinimize, "minimize remains available");
Shot("fresh");
var brand = Find<TextBlock>("Brand");
Assert(brand.IsEffectivelyVisible && brand.Bounds.Width > 50 && brand.Bounds.Height > 16, "brand at startup");
Click("Setup");
Until(() => w.OwnedWindows.Any());
var guide = w.OwnedWindows.Single();
AssertFixed(guide);
Assert(guide.Content is ScrollViewer, "fixed setup guide scrolls");
guide.Close();
Until(() => B("Refresh").IsEnabled && w.OwnedWindows.Count == 0);
Click("VoiceMode");
Assert(!Find<Border>("ModelDetails").IsVisible, "no stale guide in raw mode");
Assert(preview.IsEnabled && !B("VoiceMode").Classes.Contains("chosen") &&
    Find<TextBlock>("RawHint").IsVisible && !Find<Grid>("LevelOptions").IsVisible, "unfiltered without enrollment");
Click("Bypass");
Click("NoiseMode");
Assert(B("VoiceMode").Classes.Contains("chosen") && !preview.IsEnabled, "dual mode needs enrollment");
Assert(Find<Grid>("VoiceGuide").IsVisible && Find<Grid>("NoiseGuide").IsVisible &&
    Find<TextBlock>("NoiseDescription").Text!.Contains("抽出した後"), "dual processing order");
Click("VoiceMode");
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
Assert(start.Content?.ToString() == "仮想マイクの準備" && Find<TextBlock>("DiscordHint").Text!.Contains("USBip")
    && io.Last == null, "driver setup does not attach");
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
Assert(start.Content?.ToString() == "仮想マイクの準備" && io.Last?.Job == Job.Test, "missing ID must not start a device");
io.SetIdentity(mockId);
io.FailConnect = true;
Click("Refresh");
Until(() => preview.IsEnabled);
Assert(Find<TextBlock>("Message").Text!.Contains("USBip 接続エラー")
    && Find<TextBlock>("DiscordHint").Text!.Contains("再検出"), "attach failure leaves preview and retry available");
io.FailConnect = false;
Click("Refresh");
Until(() => preview.IsEnabled);
var routes = Find<ComboBox>("Cable");
Assert(routes.SelectedIndex == 0 && routes.SelectedItem is Device {Id: UsbAudio.Id, NeedsSetup:false}, "virtual mic");
Assert(io.Last is { Job: Job.Connect, OutputId: UsbAudio.Id, InputId: "", Voice: null } &&
    Find<TextBlock>("Message").Text!.Contains("無音"), "connect without capture");
Assert(Find<TextBlock>("DiscordHint").Text!.Contains("Teams") && Find<TextBlock>("DiscordHint").Text!.Contains(io.ConnectedMic!), "Windows endpoint name");
Shot("screen");
picker.SelectedIndex = 1;
var expectedChoice = DspSupport.Best;
Click("VoiceMode");
Click("NoiseMode");
Assert(!preview.IsEnabled, "no unenrolled preview");
Click("Enroll");
Until(() => preview.IsEnabled);
Assert(io.Last!.Job == Job.Enroll && io.Last.Processing == expectedChoice, "enroll");
Click("Start");
Until(() => Find<TextBlock>("StateLabel").Text == "送信中");
Assert(io.Last is {Job: Job.Stream, Isolate: true, BlockMs: 80, Voice.Length:48000, OutputId:UsbAudio.Id}, "voice stream");
var focus = Find<ComboBox>("Separation");
Assert(focus.ItemCount == 3 && Enum.GetValues<VoiceSeparation>().Length == 3,
    "only supported separation modes are selectable");
foreach (var separationMode in Enum.GetValues<VoiceSeparation>())
    Assert(DesktopSettings.DecodeSeparation((int)separationMode) == separationMode, "current selection unchanged");
Assert(DesktopSettings.DecodeSeparation(3) == VoiceSeparation.MultiTalker &&
    DesktopSettings.DecodeSeparation(4) == null && DesktopSettings.DecodeSeparation("3") == null,
    "migrate only the retired v0.7.6 selection");
Assert(DesktopSettings.ResolveSeparation(null, null) == VoiceSeparation.Standard &&
    DesktopSettings.ResolveSeparation(99, null) == VoiceSeparation.Standard &&
    DesktopSettings.ResolveSeparation("2", "bad") == VoiceSeparation.Standard &&
    DesktopSettings.ResolveSeparation(3, 0) == VoiceSeparation.MultiTalker &&
    DesktopSettings.ResolveSeparation(null, 0) == VoiceSeparation.Standard &&
    DesktopSettings.ResolveSeparation(null, 1) == VoiceSeparation.Focus &&
    DesktopSettings.ResolveSeparation(0, 1) == VoiceSeparation.Standard &&
    DesktopSettings.ResolveSeparation(2, 0) == VoiceSeparation.MultiTalker, "preserve explicit choices");
Assert(focus.IsEnabled && focus.SelectedIndex == 0 && io.Last.Separation == VoiceSeparation.Standard &&
    !io.Last.ReduceNoise && B("UpdateNow").IsEnabled && preview.Content?.ToString() == "4秒録音して試聴",
    "standard voice default, live focus and update");
Assert(focus.Items.Cast<ComboBoxItem>().All(item => ToolTip.GetTip(item) is string tip && tip.Contains("VoxLock")),
    "each voice mode has a model explanation");
Assert(picker.IsEnabled && io.Last.Processing == expectedChoice, "live DSP");
Assert(!preview.IsEnabled && B("VoiceMode").IsEnabled && Find<Slider>("Gain").IsEnabled, "live controls");
Assert(Find<TextBlock>("Timing").Text!.Contains("/ 80 ms　再生待ち 65 ms"), "block budget and playback queue");
Assert(agc.IsEnabled && io.Last.AutoLevel && Find<TextBlock>("AutoValue").Text!.Contains("dB"), "live correction");
Assert(B("Start").Content?.ToString() == "マイクをオフにする", "mic off action");
Shot("voice");
focus.SelectedIndex = 2;
Until(() => io.Last!.Separation == VoiceSeparation.MultiTalker && Find<TextBlock>("StateLabel").Text == "送信中");
Assert(Find<TextBlock>("VoiceModel").Text == "VoxLock Multi-talker" &&
    Find<TextBlock>("VoiceDescription").Text!.Contains("同時") && preview.Content?.ToString() == "4秒録音して比較",
    "explanation follows live switch");
Shot("multi");
var gpu = Find<CheckBox>("UseGpu");
Assert(gpu.IsVisible && gpu.IsEnabled && gpu.IsChecked == false && !io.Last.UseGpu, "CPU default on unsupported hardware");
io.Adapters = [igpu, dgpu];
gpu.IsChecked = true;
Until(() => io.Last!.UseGpu && Find<TextBlock>("StateLabel").Text == "送信中・GPU");
Assert(io.Last!.Separation == VoiceSeparation.MultiTalker && io.Streams == 1, "live GPU selection preserves separator");
var devicePicker = Find<ComboBox>("GpuPicker");
Assert(devicePicker.ItemCount == 3 && io.Last.Adapter == igpu && devicePicker.IsEnabled, "automatic supported GPU");
devicePicker.SelectedIndex = 2;
Until(() => io.Last!.Adapter == dgpu && io.Last.UseGpu);
Click("NoiseMode");
Until(() => io.Last is { Isolate: true, ReduceNoise: true, UseGpu: true, Adapter.Index: 2 });
Shot("gpu");
Assert(devicePicker.SelectedItem!.ToString()!.Contains(dgpu.Name) &&
    devicePicker.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains(dgpu.Name) == true),
    "active card name displayed");
Click("VoiceMode");
Until(() => io.Last is { Isolate: false, ReduceNoise: true, UseGpu: true, Adapter.Index: 2 });
Assert(gpu.IsVisible && devicePicker.IsEnabled && io.Streams == 1, "DPDFNet2 only keeps the GPU choice");
io.Adapters = [igpu];
Click("Refresh");
Until(() => io.Last!.Adapter == null && B("Refresh").IsEnabled && Find<TextBlock>("StateLabel").Text!.Contains("CPU"));
Assert(io.Last!.UseGpu && devicePicker.SelectedItem!.ToString()!.Contains("CPU"), "missing GPU must not select a different card");
io.Adapters = [igpu, dgpu];
Click("Refresh");
Until(() => io.Last!.Adapter == dgpu && B("Refresh").IsEnabled);
Click("VoiceMode");
Click("NoiseMode");
Until(() => io.Last is { Isolate: true, ReduceNoise: false, UseGpu: true, Adapter.Index: 2 });
devicePicker.SelectedIndex = 0;
Until(() => io.Last!.Adapter == igpu);
Assert(io.Streams == 1, "one microphone stream through GPU and filter changes");
Click("Bypass");
Until(() => io.Last!.Unfiltered && !io.Last.UseGpu && !gpu.IsVisible);
Click("Bypass");
Until(() => io.Last!.UseGpu && gpu.IsVisible && Find<TextBlock>("StateLabel").Text == "送信中・GPU");
gpu.IsChecked = false;
Until(() => !io.Last!.UseGpu && Find<TextBlock>("StateLabel").Text == "送信中");
Assert(new Update("試聴中", "", Engine: VoiceEngine.CpuFallback).DisplayStatus == "試聴中・CPUに切替" &&
    new Update("送信中", "", Engine: VoiceEngine.CpuOverBudget).Detail.Contains("間に合わない"), "GPU fallback reason");
agc.IsChecked = false;
Assert(!io.Last.Levels().autoLevel, "live manual");
agc.IsChecked = true;
Assert(io.Last.Levels().autoLevel, "live automatic");
Find<Slider>("Gain").Value = 125;
Assert(io.Last.Levels().gain == 1.25f, "live gain");
Click("Bypass");
Until(() => io.Last!.Unfiltered && Find<TextBlock>("StateLabel").Text!.Contains("フィルターなし"));
Assert(B("SaveHiddenVoice").IsVisible && B("SaveHiddenVoice").IsEnabled, "unsaved profile still accessible");
Click("Bypass");
Until(() => Find<TextBlock>("StateLabel").Text == "送信中");
Click("Start");
Until(() => preview.IsEnabled);
var blocks = Find<ComboBox>("Block");
Assert(focus.IsEnabled, "overlap focus available while idle");
focus.SelectedIndex = 0;
Assert(preview.Content?.ToString() == "4秒録音して試聴", "standard mode remains selectable");
Click("Preview");
Until(() => preview.IsEnabled);
Assert(io.Last is { Job:Job.Test, Isolate:true, Separation: VoiceSeparation.Standard }, "standard preview");
focus.SelectedIndex = 1;
Assert(preview.Content?.ToString() == "4秒録音して比較", "single capture comparison button");
Assert(Find<TextBlock>("VoiceModel").Text!.Contains("補正") &&
    Find<TextBlock>("VoiceDescription").Text!.Contains("高さ"), "focus uses pitch correction");
Shot("focus");
foreach (var (index, ms) in new[] { (1, 40), (2, 160) })
{
    blocks.SelectedIndex = index;
    Click("Preview");
    Until(() => preview.IsEnabled);
    Assert(io.Last is {Job: Job.Test, Isolate: true, Separation: VoiceSeparation.Focus} && io.Last.BlockMs == ms, "VoxLock block selection");
}
focus.SelectedIndex = 2;
Click("NoiseMode");
Click("Preview");
Until(() => preview.IsEnabled);
Assert(io.Last is {Job: Job.Test, ReduceNoise: true, Isolate: true, Separation: VoiceSeparation.MultiTalker, Voice.Length:48000}, "dual preview");
Click("Start");
Until(() => Find<TextBlock>("StateLabel").Text == "送信中");
Assert(io.Last is {Job: Job.Stream, ReduceNoise: true, Isolate: true, Separation: VoiceSeparation.MultiTalker}, "dual live stream");
Click("Start");
Until(() => preview.IsEnabled);
Click("SaveVoice");
Assert(store.Exists, "explicit save");
var oldVoice = io.Last.Voice!;
Click("Forget");
Assert(!store.Exists && !preview.IsEnabled && oldVoice.All(x=>x==0), "forget sample");
picker.SelectedIndex = 0;
Click("VoiceMode");
io.Cable = true;
Assert(preview.Content?.ToString() == "4秒録音して試聴", "noise only skips comparison");
Assert(Find<Grid>("NoiseGuide").IsVisible && !Find<Grid>("VoiceGuide").IsVisible &&
    Find<TextBlock>("NoiseDescription").Text!.Contains("区別しません"), "noise alone does not select a speaker");
Click("Refresh");
Until(() => preview.IsEnabled);
routes.SelectedIndex = 1;
int connections = io.Connections;
Click("Refresh");
Until(() => preview.IsEnabled);
Assert(routes.SelectedIndex == 1 && io.Connections == connections, "refresh leaves a selected cable alone");
Assert(Find<TextBlock>("DiscordHint").Text!.Contains("CABLE Output"), "optional VB route");
Click("Start");
Until(() => Find<TextBlock>("StateLabel").Text == "送信中");
Assert(io.Last is {Isolate:false, Voice:null, Separation:VoiceSeparation.Standard, Processing:DspMode.Auto, OutputId:"vb"}, "noise stream");
w.Close();
Until(() => !w.IsVisible);
io = new FakeAudio { Installed = true, NoInput = true };
io.SetIdentity(mockId);
w = new MainWindow(io);
w.Show();
Until(() => io.ConnectedMic != null && B("Refresh").IsEnabled);
Assert(io.Connections == 1 && io.Last is { Job: Job.Connect, InputId: "", OutputId: UsbAudio.Id }
    && !B("Start").IsEnabled && !B("Preview").IsEnabled, "silent startup with no physical microphone");
w.Close();
Until(() => !w.IsVisible);
var wizardAudio = new FakeAudio { PreferGpu = true, PreferredGpu = dgpu.Id, Adapters = [igpu, dgpu] };
var wizard = new VoiceSetup(wizardAudio, store);
Button WizardButton(string name) => wizard.FindControl<Button>(name)!;
wizard.Show();
Until(() => WizardButton("Record").IsEnabled);
Assert(wizardAudio.Last == null && !WizardButton("Keep").IsEnabled, "setup requires explicit record");
AssertFixed(wizard);
Shot("wizard", wizard);
Assert(WizardButton("Record").Bounds.Right <= WizardButton("Listen").Bounds.Left &&
    WizardButton("Skip").Bounds.Right <= WizardButton("Keep").Bounds.Left, "setup actions do not overlap");
Press(WizardButton("Record"));
Until(() => WizardButton("Keep").IsEnabled);
Assert(wizardAudio.Last is { Job: Job.Enroll, OutputId: null, UseGpu: false } && !store.Exists, "record is memory-only");
Press(WizardButton("Listen"));
Until(() => WizardButton("Keep").IsEnabled);
Assert(wizardAudio.Last is { Job: Job.Test, OutputId: null, Isolate: true, Compare:false, UseGpu: true, Adapter.Index: 2,
    Separation:VoiceSeparation.Standard } && wizard.FindControl<TextBlock>("PreviewModel")!.Text!.Contains("VoxLock v2"),
    "one local standard preview in setup");
var firstSample = wizardAudio.Last!.Voice!;
Press(WizardButton("Record"));
Until(() => WizardButton("Keep").IsEnabled);
Assert(firstSample.All(x=>x==0), "retake clears the old sample");
Press(WizardButton("Keep"));
Until(() => !wizard.IsVisible);
Assert(wizard.Saved && store.Exists, "setup saved");
wizardAudio = new FakeAudio();
wizard = new VoiceSetup(wizardAudio, store);
wizard.Show();
Until(() => WizardButton("Record").IsEnabled);
Press(WizardButton("Skip"));
Assert(store.Exists && wizardAudio.Last == null && !wizard.Saved, "skip is nondestructive");
io = new FakeAudio { Installed = true };
io.SetIdentity(mockId);
w = new MainWindow(io, store);
w.Show();
Until(() => B("Preview").IsEnabled);
Assert(B("Start").Content?.ToString() == "マイクをオンにする" && io.Last?.Job == Job.Connect, "saved voice, never autostart speech");
Shot("registered");
Click("NoiseMode");
Shot("both");
App.FitToWorkArea(w, new Size(640, 575));
Shot("compact");
AssertFixed(w);
Assert(w.Width == 624 && w.Height == 520 && B("Start").IsVisible &&
    w.GetVisualDescendants().OfType<ScrollViewer>().Any(s => s.Extent.Height > s.Viewport.Height),
    "smaller work area keeps controls and scrolls");
w.Width = 992;
w.Height = 712;
var prefs = new PreferencesWindow();
prefs.Show();
AssertFixed(prefs);
Shot("preferences", prefs);
var dark = prefs.FindControl<CheckBox>("Dark")!;
if (!OperatingSystem.IsWindows())
{
    // A palette switch must also recolor an already-rendered status message,
    // selected mode and meter, without waiting for another audio event.
    static Color Solid(IBrush? brush) => ((ISolidColorBrush)brush!).Color;
    Color[] Palette() =>
    [
        Solid(w.Background), Solid(B("VoiceMode").Background), Solid(B("Start").Background),
        Solid(Find<TextBlock>("Message").Foreground), Solid(Find<ProgressBar>("InLevel").Foreground),
        Solid(prefs.FindControl<Button>("Done")!.Background)
    ];
    var charcoal = Palette();
    Assert(charcoal[0] == Color.Parse("#201F1E") && charcoal[1] == Color.Parse("#080808"),
        "dark canvas and selected mode");
    dark.IsChecked = false;
    Until(() => w.ActualThemeVariant == Avalonia.Styling.ThemeVariant.Light);
    Shot("light");
    Assert(Palette().Zip(charcoal).All(pair => pair.First != pair.Second), "all theme brushes switched to light");
    dark.IsChecked = true;
    Until(() => w.ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark);
    Shot("dark-restored");
    Assert(Palette().SequenceEqual(charcoal), "all theme brushes restored");
}
prefs.Close();
if (!OperatingSystem.IsWindows())
{
    // Exercise the real settings dialog without writing to a user's registry.
    Click("Preferences");
    Until(() => w.OwnedWindows.Any());
    var dialog = (PreferencesWindow)w.OwnedWindows.Single();
    var languages = dialog.FindControl<ComboBox>("LanguagePicker")!;
    var reference = Messages.Load("ja");
    Assert(languages.ItemCount == 11 && languages.SelectedIndex == 1, "auto and ten languages");
    foreach (var (code, _) in Localization.Languages)
    {
        var strings = Messages.Load(code);
        Assert(reference.Keys.ToHashSet().SetEquals(strings.Keys), "complete catalog " + code);
        foreach (var (key, text) in strings)
            Assert(!string.IsNullOrWhiteSpace(text) && System.Text.CompositeFormat.Parse(text).MinimumArgumentCount ==
                System.Text.CompositeFormat.Parse(reference[key]).MinimumArgumentCount, code + " " + key);
        languages.SelectedIndex = 1 + Array.FindIndex(Localization.Languages, x => x.Code == code);
        Shot("prefs-" + code, dialog);
        Shot("main-" + code);
        var setupAudio = new FakeAudio();
        var localizedWizard = new VoiceSetup(setupAudio, new MemoryVoice());
        localizedWizard.Show();
        Until(() => localizedWizard.FindControl<Button>("Record")!.IsEnabled);
        Shot("wizard-" + code, localizedWizard);
        Assert(localizedWizard.Title == strings["VoiceSetupTitle"] &&
            localizedWizard.FindControl<Button>("Record")!.Content as string == strings["RecordVoice"]
            && setupAudio.Last == null, "setup language and recording consent " + code);
        localizedWizard.Close();
        Assert(dialog.Title == strings["SettingsTitle"] && B("UpdateNow").Content as string == strings["Update"]
            && B("Start").Content as string == strings["MicOn"] && Find<TextBlock>("Message").Text == strings["BothHint"]
            && Find<ComboBox>("Cable").SelectedItem is Device { Id: UsbAudio.Id, NeedsSetup: false }
            && Find<ComboBox>("Block").SelectionBoxItem as string == strings["StandardMs"]
            && Find<ComboBox>("Separation").SelectionBoxItem as string == strings["NoOverlap"]
            && Find<ComboBox>("SimdPicker").SelectedIndex == 0 && store.Exists, "language change " + code);
    }
    languages.SelectedIndex = 0;
    Assert(Localization.Preference == "", "use Windows display language");
    languages.SelectedIndex = 1;
    dialog.Close();
    Until(() => !w.OwnedWindows.Any());
    Console.WriteLine("Ten UI languages, format strings, device selections and Windows fallback OK");
}
Click("Forget");
Assert(!store.Exists && !B("Preview").IsEnabled, "delete persisted voice");
w.Close();
Console.WriteLine("Voice setup, preview, retake, save, skip, reload, delete, themes and dual mode OK");
Console.WriteLine("Silent USBip startup, device name, failure, retry, setup and alternate route OK");
Console.WriteLine("UI DSP selection, automatic levels, routing, offline preview, enrollment, levels, cancel, close OK");

// Exercise application restarts with distinct audio instances. No real microphone
// or user preferences are needed for these checks.
var memory = new MemoryResume();
store.Save(new VoiceProfile("mic", Enumerable.Repeat(.12f, 48000).ToArray()));
void Launch(bool cable = false, bool noInput = false, bool fail = false, bool preparing = false, bool gpuReady = false)
{
    io = new FakeAudio { Installed = true, Cable = cable, NoInput = noInput, FailStream = fail, Preparing = preparing, PreferGpu = gpuReady };
    io.SetIdentity(mockId);
    w = new MainWindow(io, store, memory);
    w.Show();
}
bool Live() => Find<TextBlock>("StateLabel").Text?.StartsWith("送信中") == true;
bool Idle() => B("Refresh").IsEnabled && !B("Start").Classes.Contains("stopping");
void Quit()
{
    w.Close();
    Until(() => !w.IsVisible);
}
Launch(gpuReady: true);
Until(Idle);
Assert(Find<CheckBox>("UseGpu").IsChecked == true && io.Last is { UseGpu: false },
    "GPU default on capable PC, silent connection never loads a voice model");
Assert(memory.Last == null && io.Last?.Job == Job.Connect, "first run must be silent");
Click("NoiseMode");
Find<ComboBox>("Input").SelectedIndex = 0; // Non-default microphone
Find<ComboBox>("Block").SelectedIndex = 2;
Find<ComboBox>("Separation").SelectedIndex = 2;
Find<Slider>("Strength").Value = 55;
Click("Start");
Until(Live);
Assert(io.Last is { UseGpu: true, Adapter.Index: 0 } && io.Streams == 1, "GPU selected before first stream");
Find<TextBlock>("Notice").Text = SumiMic.Core.Messages.Tr("UpToDate", ReleaseUpdater.Current);
Find<Border>("NoticeBox").IsVisible = true;
Shot("gpu-both");
var scroll = Find<ScrollViewer>("MainScroll");
Console.WriteLine($"Dual filter layout: {w.Width} x {w.Height}, content {scroll.Extent.Height}, viewport {scroll.Viewport.Height}");
Assert(scroll.Extent.Height <= scroll.Viewport.Height + 1 && Find<Slider>("Gain").IsVisible,
    "GPU + both filters + saved profile + update notice should fit in the standard window");
w.Height = 620;
Shot("gpu-short");
Console.WriteLine($"Short window: {w.Width} x {w.Height}, content {scroll.Extent.Height}, viewport {scroll.Viewport.Height}");
Assert(scroll.Extent.Height <= scroll.Viewport.Height + 1, "dual GPU layout fits a short desktop");
// Reserve a Windows 11 taskbar (48 logical pixels) as well as the
// application frame and margins reserved by the normal startup path.
foreach (double scale in new[] { 1d, 1.25 })
{
    w.Height = 712;
    var workArea = new PixelSize(1280, 768 - (int)(48 * scale)).ToSize(scale);
    App.FitToWorkArea(w, workArea);
    Shot($"desktop-1280x768-{100*scale:F0}");
    Console.WriteLine($"1280x768 at {scale:P0}: window {w.Width} x {w.Height}, content {scroll.Extent.Height}, viewport {scroll.Viewport.Height}");
    Assert(w.Width + 16 <= workArea.Width && w.Height + 55 <= workArea.Height + 1,
        "window and Windows borders fit the desktop");
    Assert(scroll.Extent.Height <= scroll.Viewport.Height + 1 && scroll.Extent.Width <= scroll.Viewport.Width + 1,
        "both filters and update notification fit at " + scale);
    foreach (Control c in new Control[] { Find<Slider>("Gain"), Find<Slider>("Strength"),
        Find<ComboBox>("Cable"), Find<ComboBox>("GpuPicker"), Find<ComboBox>("Separation"), B("Start"), B("Preview") })
    {
        var point = c.TranslatePoint(new Point(0, 0), w);
        Assert(c.IsEffectivelyVisible && point is { X: >= 0, Y: >= 0 } top &&
            top.X + c.Bounds.Width <= w.ClientSize.Width + 1 && top.Y + c.Bounds.Height <= w.ClientSize.Height + 1,
            $"on screen at {scale}: {c.Name}");
    }
}
w.Height = 712;
Assert(memory.Last is { InputId:"webcam", OutputId:UsbAudio.Id, Noise:true, Voice:true, BlockMs:160, MultiTalker:true, OverlapFocus:false },
    "remember confirmed stream immediately, before shutdown");
Find<CheckBox>("AutoLevel").IsChecked = false;
Find<Slider>("Gain").Value = 0;
Assert(memory.Last is { Gain:0, AutoLevel:false }, "mute saved immediately");
Quit();
var sent = memory.Last!;
Assert(sent is { Gain:0, Strength:55, AutoLevel:false }, "exit while live keeps resume");
Assert(ResumeStore.Decode(JsonSerializer.SerializeToUtf8Bytes(sent)) == sent, "current record round trip");
var legacy = JsonSerializer.SerializeToNode(sent with { MultiTalker = false })!.AsObject();
legacy["SepFormer"] = false;
Assert(ResumeStore.Decode(JsonSerializer.SerializeToUtf8Bytes(legacy)) == (sent with { MultiTalker = false }),
    "do not opt standard users into multi-talker");
legacy["SepFormer"] = true;
foreach (string flag in new[] { "MultiTalker", "OverlapFocus", "Voice" })
{
    legacy[flag] = flag != "Voice";
    try
    {
        ResumeStore.Decode(JsonSerializer.SerializeToUtf8Bytes(legacy));
        throw new Exception("Conflicting legacy resume flags accepted");
    }
    catch (InvalidDataException) { }
    legacy[flag] = flag == "Voice";
}
memory.Last = ResumeStore.Decode(JsonSerializer.SerializeToUtf8Bytes(legacy));
Assert(memory.Last == sent, "migrate v0.7.6 mode without changing devices, mute or profile");
Console.WriteLine("Retired selection, saved stream migration and invalid resume checks OK");
Launch(gpuReady: true);
Until(Live);
Assert(io.Last is { UseGpu: true, Adapter.Index: 0 }, "GPU selected before automatic resume");
Assert(io.Last is { Job:Job.Stream, InputId:"webcam", OutputId:UsbAudio.Id, ReduceNoise:true,
    Isolate:true, BlockMs:160, Strength:.55f, Gain:0, AutoLevel:false, Separation:VoiceSeparation.MultiTalker, Voice.Length:48000 }
    && Find<ComboBox>("Separation").SelectedIndex == 2 && io.Streams == 1,
    "restart using exact devices, dual filters, saved profile and live levels");
Assert(Find<TextBlock>("ResumeHint").Text!.Contains("再開しました"), "automatic resume indicated");
w.Hide();
w.Show();
Dispatcher.UIThread.RunJobs();
Assert(io.Streams == 1 && memory.Takes == 2, "reopening cannot restart a stream twice");
Find<Slider>("Gain").Value = 100;
// Pump the real dispatcher so the delayed level-save timer can fire.
using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4)))
{
    using var poll = DispatcherTimer.Run(() =>
    {
        if (memory.Last?.Gain == 100) deadline.Cancel();
        return !deadline.IsCancellationRequested;
    }, TimeSpan.FromMilliseconds(20));
    Dispatcher.UIThread.MainLoop(deadline.Token);
}
Assert(memory.Last?.Gain == 100 && io.Last!.Levels().gain == 1, "live updates persisted while streaming");
Assert(Find<TextBlock>("VoiceModel").Text == "VoxLock Multi-talker", "resumed model explanation");
Shot("resumed");
Click("Start");
Assert(memory.Last == null, "explicit stop clears resume immediately");
Until(Idle);
Quit();
Launch();
Until(Idle);
Assert(io.Streams == 0 && io.Last?.Job == Job.Connect, "remain off after explicit stop");
Click("Preview");
Until(Idle);
Assert(memory.Last == null, "preview does not arm resume");
Click("Enroll");
Until(Idle);
Click("Start");
Until(Live);
Assert(memory.Last == null, "unsaved replacement must not resume with old saved profile");
Quit();
foreach (var bad in new[] {sent with { InputId="missing" }, sent with { OutputId="missing" },
    sent with { UsbId="AAAA:1111" }, sent with { ProfileId="changed" }, sent with { BlockMs=25 },
    sent with { Voice=false, Noise=false }, sent with { Gain=151 }})
{
    memory.Write(bad);
    Launch();
    Until(Idle);
    Assert(io.Streams == 0 && memory.Last == null && Find<TextBlock>("Notice").Text!.Contains("見送り"),
        "never substitute input, output, USB ID, profile or invalid settings");
    Quit();
}
memory.Write(sent);
Launch(noInput:true);
Until(Idle);
io.NoInput = false;
Click("Refresh");
Until(Idle);
Assert(io.Streams == 0 && memory.Last == null, "a later refresh cannot open the microphone");
Quit();
memory.Write(sent);
Launch();
Until(Live);
io.Disconnect = true;
Until(Idle);
Assert(memory.Last == null && Find<TextBlock>("Message").Text!.Contains("test disconnect"),
    "a stream that failed after starting must not be resumed");
Quit();
memory.Write(sent);
Launch(fail:true);
Until(Idle);
Assert(io.Streams == 1 && memory.Last == null && Find<TextBlock>("Message").Text!.Contains("test failure"),
    "failed stream is not retried");
Quit();
memory.Write(sent);
Launch(preparing:true);
Until(() => Find<TextBlock>("StateLabel").Text == "起動テスト");
Click("Start");
Until(Idle);
Assert(memory.Last == null, "cancelled startup is not remembered");
Quit();
store.Delete();
memory.Write(sent);
Launch(cable:true);
Until(Idle);
Assert(io.Streams == 0 && memory.Last == null, "missing voice cannot fall back to ambient mode");
Find<ComboBox>("Cable").SelectedIndex = 1;
Click("NoiseMode");
Click("VoiceMode");
Click("Start");
Until(Live);
Find<Slider>("Gain").Value = 88;
Quit();
Assert(memory.Last is {Voice:false, Noise:true, Gain:88, OutputId:"vb"}, "flush live edits on shutdown");
Launch(cable:true);
Until(Live);
Assert(io.Last is { Job:Job.Stream, OutputId:"vb", Isolate:false, ReduceNoise:true, Gain:.88f, Voice:null },
    "resume noise-only cable without enrollment");
if (!OperatingSystem.IsWindows())
{
    Click("Preferences");
    var panel = w.OwnedWindows.OfType<PreferencesWindow>().Single();
    var toggle = panel.FindControl<CheckBox>("ResumeSending")!;
    Assert(toggle.IsChecked == true, "resume enabled by default");
    toggle.IsChecked = false;
    Assert(memory.Last == null && Live() && !Find<TextBlock>("ResumeHint").IsVisible,
        "disabling clears state without interrupting the current call");
    toggle.IsChecked = true;
    Assert(memory.Last != null, "re-enabling a live stream records it");
    toggle.IsChecked = false;
    panel.Close();
    Quit();
    Assert(memory.Last == null, "disabled on exit");
}
else
{
    Click("Start");
    Until(Idle);
    Quit();
}
Console.WriteLine("Live resume, explicit stop, opt-out, profile, exact devices, gain, mute, dual filtering and failed startup OK");

// A fresh raw send is explicit, can be resumed muted, and never opens a profile.
Launch(cable:true);
Until(Idle);
Click("Bypass");
Click("Preview");
Until(Idle);
Assert(io.Last is { Job:Job.Test, Unfiltered:true, Voice:null }, "raw preview");
Click("Start");
Until(Live);
Click("VoiceMode");
Assert(io.Last!.Unfiltered && Find<TextBlock>("Notice").Text!.Contains("登録が必要"), "no false indication of isolation");
Find<Slider>("Gain").Value = 0;
Quit();
var raw = memory.Last!;
Assert(raw is { Voice:false, Noise:false, Gain:0, Unfiltered:true, ProfileId:null } &&
       !((raw with { Unfiltered = false }).Matches(new("mic",""), new(UsbAudio.Id,""), mockId, null)),
    "only explicitly unfiltered records can resume");
Launch(cable:true);
Until(Live);
Assert(io.Last is {Unfiltered:true, Gain:0} && Find<TextBlock>("RawHint").IsVisible, "raw restart stays muted");
Click("Start");
Until(Idle);
Quit();

store.Save(new VoiceProfile("mic", Enumerable.Repeat(.14f, 48000).ToArray()));
int checks = 0, installs = 0;
var download = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
io = new FakeAudio { Installed = true, Cable = true };
io.SetIdentity(mockId);
w = new MainWindow(io, store, memory)
{
    CheckRelease = _ => Task.FromResult<ReleaseAsset?>(++checks == 1 ? null :
        new ReleaseAsset(new Version(1,2,3), "fixture", "", 1, "")),
    InstallRelease = async (_, _, allowed, _, _) =>
    {
        ++installs;
        await download.Task;
        if (!allowed()) throw new InvalidOperationException();
    }
};
w.Show();
Until(Idle);
Click("NoiseMode");
Click("Start");
Until(Live);
Click("Bypass");
Until(Live);
Assert(io.Last is {Unfiltered:true, Voice:null} && memory.Last is {Unfiltered:true} && io.Streams == 1,
    "turn off both at once without stopping");
Shot("unfiltered");
if (!OperatingSystem.IsWindows())
{
    var activeRequest = io.Last;
    Click("Preferences");
    Until(() => w.OwnedWindows.Any());
    var dialog = (PreferencesWindow)w.OwnedWindows.Single();
    var languages = dialog.FindControl<ComboBox>("LanguagePicker")!;
    languages.SelectedIndex = 2;
    Until(() => B("Start").Content as string == "Turn mic off");
    Assert(B("Bypass").Content as string == "Restore filters" && io.Streams == 1 && io.Last == activeRequest
        && memory.Last is { Unfiltered: true }, "live language change preserves the mic and bypass");
    languages.SelectedIndex = 1;
    dialog.Close();
    Until(() => !w.OwnedWindows.Any());
}
Click("Bypass");
Until(Live);
Assert(io.Last is {Isolate:true, ReduceNoise:true} && memory.Last is {Voice:true, Noise:true, Unfiltered:false},
    "both filters restored");
Click("VoiceMode");
Until(Live);
Assert(io.Last is {Isolate:false, ReduceNoise:true}, "noise only");
Click("NoiseMode");
Until(Live);
Assert(io.Last!.Unfiltered, "disable last filter");
Click("VoiceMode");
Find<ComboBox>("Block").SelectedIndex = 1;
Find<ComboBox>("Separation").SelectedIndex = 1;
Find<ComboBox>("SimdPicker").SelectedIndex = 1;
Find<ComboBox>("Input").SelectedIndex = 0;
Find<ComboBox>("Cable").SelectedIndex = 1;
Until(Live);
Assert(io.Last is {Isolate:true, ReduceNoise:false, InputId:"webcam", OutputId:"vb",
    BlockMs:40, Separation:VoiceSeparation.Focus} && io.Last.Processing != DspMode.Auto &&
    memory.Last is {Voice:true, Noise:false, OverlapFocus:true, InputId:"webcam", OutputId:"vb", BlockMs:40} &&
    io.Streams == 1 && io.Connections == 1, "rapid edits apply only newest route, DSP, speaker model and block");
Click("Refresh");
Until(() => B("Refresh").IsEnabled);
Assert(Live() && io.Streams == 1 && Find<ComboBox>("Cable").SelectedIndex == 1, "refresh does not restart or substitute");
Click("UpdateNow");
Until(() => B("UpdateNow").IsEnabled);
Assert(Live() && checks == 1 && installs == 0 && Find<TextBlock>("Notice").Text!.Contains("最新版"), "live check");
void UpdateDecision(string name)
{
    Click("UpdateNow");
    Until(() => w.OwnedWindows.Any(x => x.Title == "SumiMic の更新"));
    var window = w.OwnedWindows.Single(x => x.Title == "SumiMic の更新");
    AssertFixed(window);
    window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name)
        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
UpdateDecision("Later");
Until(() => B("UpdateNow").IsEnabled);
Assert(Live() && installs == 0, "defer update while sending");
UpdateDecision("Install");
Until(() => installs == 1);
Assert(Live() && !B("UpdateNow").IsEnabled, "download keeps stream active");
Click("Start");
Until(Idle);
Click("Start");
Until(Live);
download.SetResult();
Until(() => B("UpdateNow").IsEnabled);
Assert(Live() && w.IsVisible && Find<TextBlock>("Notice").Text!.Contains("保留"), "never interrupt a new call");
UpdateDecision("Install");
Until(() => !w.IsVisible);
Assert(installs == 2 && memory.Last is { Voice:true, Noise:false, OverlapFocus:true, OutputId:"vb" },
    "confirmed upgrade exits with active settings armed");
Console.WriteLine("Live bypass, restoration, rapid configuration, refresh, mute, resume, live update guards and restart OK");

sealed class MemoryResume : IResumeStore
{
    internal StreamResume? Last;
    internal int Takes;
    public StreamResume? Take() { ++Takes; var last = Last; Last = null; return last; }
    public void Write(StreamResume? stream) => Last = stream;
}

sealed class FakeAudio : IAudio
{
    public bool PreferGpu { get; init; }
    public string? PreferredGpu { get; init; }
    public GpuAdapter[] Adapters { get; set; } = [new("igpu", "Intel(R) UHD Graphics 630", 101, 0),
        new("dgpu", "NVIDIA GeForce RTX 4060", 202, 2)];
    public GpuOptions Gpus(bool? enabled = null) =>
        DesktopSettings.ResolveGpu(enabled ?? PreferGpu, PreferredGpu, () => Adapters);
    public bool Cable, Installed, FailConnect, NoInput, FailStream, Preparing;
    public int Connections, Streams;
    public volatile bool Disconnect;
    public string? ConnectedMic { get; private set; }
    public UsbIdentity? Identity { get; private set; }
    public void SetIdentity(UsbIdentity? identity) => Identity = identity;
    public Request? Last;
    public Endpoints List() => new(NoInput ? [] : [new("webcam", "Webcam"), new("mic","マイク (USB Audio Device)")],
        [UsbAudio.Route(Installed, Identity),
            ..(Cable ? new Device[] {new("vb","CABLE Input (VB-Audio Virtual Cable)")} : [])], "mic");
    public float[]? Run(Request r, Action<Update> report, CancellationToken stop)
    {
        Last = r;
        if (r.Job == Job.Connect)
        {
            ++Connections;
            if (FailConnect) throw new IOException("USBip 接続エラー");
            ConnectedMic = "マイク (2- SumiMic)";
            return null;
        }
        if (r.Job == Job.Enroll) return Enumerable.Repeat(.12f, 48000).ToArray();
        if (r.Job == Job.Test) report(new("試聴中", "", TimeMs: 12));
        if (r.Job == Job.Stream)
        {
            ++Streams;
            if (FailStream) throw new IOException("test failure");
            if (Preparing)
            {
                report(new("起動テスト", ""));
                stop.WaitHandle.WaitOne();
                return null;
            }
            if (r.OutputId == UsbAudio.Id) ConnectedMic = "マイク (2- SumiMic)";
            while (!stop.IsCancellationRequested)
            {
                var next = r.Live!.Current;
                Last = next;
                report(next.Unfiltered
                    ? new("送信中", "フィルターなしで送信中です。周囲の声や環境音も届きます。", .29f, .29f, .01, 0, true, 0, 20, 10, next)
                    : new("送信中", "Discord / Teams のマイクに SumiMic を選んでください。", .29f,.13f, 48.5,0,true,3.2f,65,
                        next.Isolate ? next.BlockMs : 10, next, !next.UseGpu ? VoiceEngine.Cpu : next.Adapter == null ? VoiceEngine.CpuFallback : VoiceEngine.DirectML));
                do
                {
                    if (Disconnect) throw new IOException("test disconnect");
                } while (!stop.WaitHandle.WaitOne(10) && ReferenceEquals(next, r.Live.Current));
            }
        }
        return null;
    }
}

sealed class MemoryVoice : IVoiceStore
{
    private byte[]? _blob;
    public bool Exists => _blob != null;
    public VoiceProfile? Load() => _blob == null ? null : VoiceStore.Decode(_blob);
    public void Save(VoiceProfile profile) => _blob = VoiceStore.Encode(profile);
    public void Delete() => _blob = null;
}
