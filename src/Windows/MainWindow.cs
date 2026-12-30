using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using SumiMic.Core;

namespace SumiMic;

public sealed partial class MainWindow : Window
{
    private sealed record DspChoice(DspMode Mode)
    {
        public override string ToString() => Tr("DspPrefix") + DspSupport.Name(Mode);
    }

    private readonly IAudio _audio;
    private bool _voice = true, _noise, _loading, _closing, _closed, _opened;
    private readonly IVoiceStore? _store;
    private bool _saved;
    private string? _sampleMic;
    private CancellationTokenSource? _current;
    private Job _job;
    private float[]? _sample;
    private float _strength = 1, _gain = 1;
    private bool _autoLevel = true;

    public MainWindow() : this(new WindowsAudio(), new VoiceStore(), new ResumeStore()) { }

    internal MainWindow(IAudio audio, IVoiceStore? store = null, IResumeStore? resumeStore = null)
    {
        _audio = audio;
        _store = store;
        _resumeStore = resumeStore;
        _saveLevels.Tick += (_, _) => RememberStream();
        InitializeComponent();
        DspMode[] modes = [DspMode.Auto, DspMode.Avx512, DspMode.Avx2, DspMode.Sse2];
        SimdPicker.ItemsSource = modes.Where(DspSupport.Supports).Select(m => new DspChoice(m)).ToArray();
        SimdPicker.SelectedIndex = 0;
        Opened += async (_, _) =>
        {
            if (_opened) return;
            _opened = true;
            try
            {
                if (_store?.Load() is { } profile)
                {
                    _sample = profile.Sample;
                    _sampleMic = profile.Microphone;
                    _saved = true;
                }
            }
            catch (Exception) { NotifyUser(Tr("LoadVoiceFailed")); }
            await Scan(TakeResume());
        };
        Refresh.Click += async (_, _) =>
        {
            if (Streaming) await RefreshDevices();
            else await Scan();
        };
        Input.SelectionChanged += (_, _) => SettingsChanged();
        Cable.SelectionChanged += (_, _) => SettingsChanged();
        Block.SelectionChanged += (_, _) => SettingsChanged();
        BindGpu();
        SizeChanged += (_, e) => ArrangePanels(e.NewSize);
        SimdPicker.SelectionChanged += (_, _) => SettingsChanged();
        Bypass.Click += (_, _) =>
        {
            if (_voice || _noise) Modes(false, false);
            else Modes(_previousNoise, _previousVoice);
        };
        NoiseMode.Click += (_, _) => Modes(!_noise, _voice);
        VoiceMode.Click += (_, _) => Modes(_noise, !_voice);
        DescribeModes();
        Separation.SelectedIndex = (int)DesktopSettings.ReadSeparation();
        ShowModelDetails();
        Separation.SelectionChanged += (_, _) =>
        {
            if (_selecting) return;
            ShowModelDetails();
            SettingsChanged();
            if (_loading || (_resuming && !_sending)) return;
            try { DesktopSettings.WriteSeparation(SelectedSeparation); }
            catch (Exception) { NotifyUser(Tr("SaveOverlapFailed")); }
        };
        Strength.ValueChanged += (_, _) => Levels();
        Gain.ValueChanged += (_, _) => Levels();
        AutoLevel.IsCheckedChanged += (_, _) =>
        {
            Volatile.Write(ref _autoLevel, AutoLevel.IsChecked == true);
            LevelsChanged();
            ShowCorrection(null);
        };
        Enroll.Click += async (_, _) => await Run(Job.Enroll);
        SaveVoice.Click += (_, _) => SaveSample();
        SaveHiddenVoice.Click += (_, _) => SaveSample();
        Forget.Click += (_, _) =>
        {
            try { _store?.Delete(); }
            catch (Exception) { Idle(Tr("DeleteFailed"), true); return; }
            ForgetSample();
            Idle(Tr("Deleted"));
        };
        Preview.Click += async (_, _) => await Run(Job.Test);
        Start.Click += async (_, _) =>
        {
            if (_current != null) { Cancel(); return; }
            if (_voice && _sample == null && Input.SelectedItem != null) { await Run(Job.Enroll); return; }
            if (Cable.SelectedItem is not Device { NeedsSetup: false }) { await Help(); return; }
            NotifyUser("");
            await Run(Job.Stream);
        };
        Setup.Click += async (_, _) => await Help();
        Preferences.Click += async (_, _) => await ShowSettings();
        UpdateNow.Click += async (_, _) => await Update(manual: true);
        Closed += (_, _) =>
        {
            _closed = true;
            _saveLevels.Stop();
            ReleaseDesktop();
            ForgetSample();
            (_audio as IDisposable)?.Dispose();
        };
        Closing += (_, e) =>
        {
            if (!_closing && _tray != null && e.CloseReason == WindowCloseReason.WindowClosing)
            {
                e.Cancel = true;
                MinimizeToTray();
                return;
            }
            if (_current != null) { _closing = true; e.Cancel = true; Cancel(); }
        };
        Idle();
    }

    private bool _stacked;

    private void ArrangePanels(Size size)
    {
        LayoutRoot.Classes.Set("short", size.Height < 700);
        SetFilterSpacing();
        bool narrow = size.Width < 910;
        bool low = !narrow && size.Height < 610;
        if (LayoutRoot.Classes.Contains("low") != low)
        {
            LayoutRoot.Classes.Set("low", low);
            GainRow.RowSpacing = low ? 0 : 8;
            Grid.SetRow(Gain, low ? 0 : 1);
            Grid.SetColumn(Gain, low ? 1 : 0);
            Grid.SetColumnSpan(Gain, low ? 1 : 3);
            ActionBar.ColumnDefinitions = new ColumnDefinitions(low ? "Auto,*,*" : "Auto,*");
            Grid.SetColumn(Start, low ? 2 : 1);
            Grid.SetRow(ResumeHint, low ? 0 : 1);
            Grid.SetColumn(ResumeHint, low ? 1 : 0);
            Grid.SetColumnSpan(ResumeHint, low ? 1 : 2);
            ResumeHint.Margin = new Thickness(0, low ? 0 : 9, 0, 0);
            ShowModelDetails();
        }
        if (_stacked == narrow) return;
        _stacked = narrow;
        ControlGrid.ColumnDefinitions = new ColumnDefinitions(narrow ? "*" : "368,*");
        Grid.SetColumn(FilterCard, narrow ? 0 : 1);
        Grid.SetRow(FilterCard, narrow ? 1 : 0);
        ControlGrid.RowSpacing = narrow ? 12 : 0;
        Grid.SetColumn(NoticeBox, narrow ? 0 : 1);
        Grid.SetColumnSpan(NoticeBox, narrow ? 5 : 1);
        Grid.SetRow(NoticeBox, narrow ? 1 : 0);
    }

    private VoiceSeparation SelectedSeparation => Separation.SelectedIndex switch
    {
        1 => VoiceSeparation.Focus,
        2 => VoiceSeparation.MultiTalker,
        _ => VoiceSeparation.Standard
    };

    private void DescribeModes()
    {
        foreach (var mode in Enum.GetValues<VoiceSeparation>())
        {
            var item = (ComboBoxItem)Separation.Items[(int)mode]!;
            var (name, description) = ModelGuide.Voice(mode);
            ToolTip.SetTip(item, $"{name}　{description}");
            Avalonia.Automation.AutomationProperties.SetHelpText(item, description);
        }
    }

    private void DescribeFilters()
    {
        bool raw = !_voice && !_noise;
        FilterTitle.Text = raw ? Tr("Unfiltered") : Tr("Filters");
        Bypass.Content = raw ? Tr("RestoreFilters") : Tr("Bypass");
    }

    private void SetFilterSpacing() =>
        FilterOptions.Spacing = LayoutRoot.Classes.Contains("short") ? 6 : _voice && _noise ? 9 : 12;

    private void ShowModelDetails()
    {
        SetFilterSpacing();
        ModelDetails.IsVisible = (_voice || _noise) && !LayoutRoot.Classes.Contains("low");
        GpuRow.IsVisible = UseGpu.IsVisible = _voice || _noise;
        VoiceGuide.IsVisible = _voice;
        NoiseGuide.IsVisible = _noise;
        var (name, description) = ModelGuide.Voice(SelectedSeparation);
        VoiceModel.Text = name;
        VoiceDescription.Text = description;
        Avalonia.Automation.AutomationProperties.SetHelpText(Separation, $"{name}　{description}");
        NoiseDescription.Text = _voice
            ? Tr("NoiseAfter")
            : Tr("NoiseOnly");
        ToolTip.SetTip(VoiceMode, $"{name}　{description}");
        ToolTip.SetTip(NoiseMode, NoiseDescription.Text);
    }

    private void Levels()
    {
        Volatile.Write(ref _strength, (float)Strength.Value / 100);
        Volatile.Write(ref _gain, (float)Gain.Value / 100);
        LevelsChanged();
        StrengthValue.Text = $"{Strength.Value:0}%";
        GainValue.Text = $"{Gain.Value:0}%";
        ShowCorrection(null);
    }

    private void ShowCorrection(float? db)
    {
        AutoValue.Text = Gain.Value == 0 ? Tr("Muted") : !_autoLevel ? Tr("Manual")
            : db is float value ? Tr("Correction", value)
            : Tr("AutoHint");
    }

    private void SaveSample()
    {
        if (_sample == null || _sampleMic == null || _store == null) return;
        try
        {
            _store.Save(new VoiceProfile(_sampleMic, _sample));
            _saved = true;
            if (Streaming)
            {
                if (!_switching) ConfirmStream(_live!.Current);
                ReadyControls();
                NotifyUser(Tr("SavedHere"));
            }
            else Idle(Tr("Encrypted"));
        }
        catch (Exception) { NotifyUser(Tr("SessionOnly")); }
    }

    private void ForgetSample()
    {
        if (_sample != null) Array.Clear(_sample);
        _sample = null;
        _sampleMic = null;
        _saved = false;
    }

    private void Modes(bool noise, bool voice)
    {
        if (Streaming && voice && _sample == null)
        {
            NotifyUser(Tr("NeedVoiceLive"));
            return;
        }
        if ((_noise || _voice) && !noise && !voice)
            (_previousNoise, _previousVoice) = (_noise, _voice);
        _noise = NoiseOptions.IsVisible = NoiseTick.IsVisible = noise;
        _voice = VoiceOptions.IsVisible = VoiceTick.IsVisible = voice;
        NoiseMode.Classes.Set("chosen", noise);
        VoiceMode.Classes.Set("chosen", voice);
        bool raw = !voice && !noise;
        DescribeFilters();
        RawHint.IsVisible = raw;
        LevelOptions.IsVisible = !raw;
        ShowModelDetails();
        SettingsChanged();
    }

    private void ReadyControls()
    {
        bool mic = Input.SelectedItem is Device;
        var route = Cable.SelectedItem as Device;
        bool setup = route == null || route.NeedsSetup;
        bool ready = !_loading && !_loadingGpu && _current == null;
        bool needsVoice = mic && _voice && _sample == null;
        bool canSend = mic && !needsVoice;
        bool editable = ready || Streaming;
        UpdateNow.IsEnabled = editable && !_updating;
        Input.IsEnabled = editable && mic && !_refreshing;
        Cable.IsEnabled = editable && route != null && !_refreshing;
        Refresh.IsEnabled = editable && !_refreshing && !_loadingGpu;
        Setup.IsEnabled = editable;
        Bypass.IsEnabled = NoiseMode.IsEnabled = VoiceMode.IsEnabled = editable;
        UseGpu.IsEnabled = editable && (_voice || _noise) && !_loadingGpu && !_refreshing;
        GpuPicker.IsVisible = UseGpu.IsChecked == true;
        GpuPicker.IsEnabled = UseGpu.IsEnabled && _gpus.Enabled && (_gpus.Adapters.Length != 0 || _gpus.Preferred != null);
        SimdPicker.IsEnabled = Block.IsEnabled = Separation.IsEnabled = editable;
        NoiseOptions.IsEnabled = AutoLevel.IsEnabled = Gain.IsEnabled = editable;
        Enroll.IsEnabled = ready && mic;
        Forget.IsEnabled = ready;
        SaveVoice.IsEnabled = SaveHiddenVoice.IsEnabled = editable;
        SaveVoice.Content = _store?.Exists == true ? Tr("Replace") : Tr("SaveLocal");
        SaveVoice.IsVisible = _store != null && _sample != null && !_saved;
        SaveHiddenVoice.IsVisible = !_voice && SaveVoice.IsVisible;
        SaveHiddenVoice.Content = _store?.Exists == true ? Tr("ReplaceTemporary") : Tr("SaveTemporary");
        Forget.IsVisible = _sample != null || _store?.Exists == true;
        VoiceText.Text = _sample == null ? Tr("EnrollHint")
            : _saved ? Tr("Registered") : _store?.Exists == true ? Tr("PreviousSaved") : Tr("Temporary");
        Enroll.Content = _sample == null ? Tr("Enroll") : Tr("ReEnroll");
        Preview.IsEnabled = ready && canSend;
        Preview.Content = _voice && SelectedSeparation != VoiceSeparation.Standard ? Tr("Compare") : Tr("Preview");
        Start.IsEnabled = !_loading && (!_loadingGpu || _current != null) && _current?.IsCancellationRequested != true && (_current != null || setup || mic);
        Start.Classes.Set("stopping", _current != null);
        UpdateResumeHint();
        Start.Content = _current != null ? _job == Job.Stream ? Tr("MicOff") : Tr("Cancel")
            : needsVoice ? Tr("Enroll") : setup ? Tr("SetUpMic") : Tr("MicOn");
        if (setup)
            DiscordHint.Text = Tr("GuideUsb");
        else if (route?.Id == UsbAudio.Id)
            DiscordHint.Text = _audio.ConnectedMic is string name ? Tr("ChatMic", name)
                : _current != null && _job is (Job.Connect or Job.Stream) ? Tr("CheckWindowsMic")
                : Tr("Reconnect");
        else
        {
            string dest = (route?.Name.Split('(')[0].Trim() ?? "").Replace(" Input", " Output", StringComparison.OrdinalIgnoreCase);
            if (!dest.Contains("Output", StringComparison.OrdinalIgnoreCase)) dest = "CABLE Output";
            DiscordHint.Text = Tr("ChatMic", dest);
        }
    }

    private void Idle(string? detail = null, bool error = false)
    {
        ReadyControls();
        string? text = Input.SelectedItem == null ? Tr("PlugMic")
            : _voice && _sample == null ? Tr("VoiceFirst")
            : Cable.SelectedItem is not Device { NeedsSetup: false } ? Tr("SetupPreview")
            : !_voice && !_noise ? Tr("RawReady")
            : _voice && SelectedSeparation == VoiceSeparation.MultiTalker ? Tr("CompareMulti")
            : _voice && SelectedSeparation == VoiceSeparation.Focus ? Tr("CompareFocus")
            : _voice && _noise ? Tr("BothHint")
            : Cable.SelectedItem is Device { Id: UsbAudio.Id } && _audio.ConnectedMic != null
                ? Tr("ConnectedSilent")
            : Tr("PreviewHint");
        ShowStatus(new(error ? Tr("Stopped") : Tr("Idle"), detail ?? text), error);
    }

    private void ShowStatus(Update info, bool error = false)
    {
        string status = info.Sending && !_voice && !_noise ? Tr("LiveRaw") : info.DisplayStatus;
        if (StateLabel.Text != status) UpdateTray(status);
        StateLabel.Text = status;
        ShowCorrection(info.Sending ? info.CorrectionDb : null);
        Dot.Classes.Set("error", error);
        Dot.Classes.Set("live", info.Sending && !error);
        Dot.Classes.Set("busy", _current != null && !info.Sending && !error);
        Message.Classes.Set("error", error);
        Message.Text = info.Detail;
        Timing.Text = info.Sending
            ? Tr("Timing", info.TimeMs, info.BudgetMs, info.QueuedMs, info.Gaps)
            : info.TimeMs > 0 ? Tr("Average", info.TimeMs) : Tr("Mono");
        Meter(InLevel, InDb, info.Input);
        Meter(OutLevel, OutDb, info.Output);
    }

    private static void Meter(ProgressBar bar, TextBlock label, float peak)
    {
        double db = peak > 0 ? Math.Clamp(20 * Math.Log10(peak), -60, 0) : -60;
        bar.Value = (db + 60) * (100d / 60);
        label.Text = db <= -60 ? "−∞ dB" : $"{db:F1} dB";
    }

    private async Task Scan(StreamResume? resume = null)
    {
        if (_loading || _current != null) return;
        _loading = true;
        ReadyControls();
        ShowStatus(new(Tr("Checking"), Tr("CheckingDevices")));
        string? old = resume?.InputId ?? (Input.SelectedItem as Device)?.Id ?? _sampleMic;
        string? outId = resume?.OutputId ?? (Cable.SelectedItem as Device)?.Id;
        string? failure = null;
        try
        {
            var list = Task.Run(_audio.List);
            var options = Task.Run(() => _audio.Gpus());
            await Task.WhenAll(list, options);
            if (_closed || _closing) return;
            SetGpus(await options);
            var devices = await list;
            Input.ItemsSource = devices.Inputs;
            Cable.ItemsSource = devices.Outputs;
            Input.SelectedItem = devices.Inputs.FirstOrDefault(d => d.Id == old)
                ?? devices.Inputs.FirstOrDefault(d => d.Id == devices.Preferred)
                ?? devices.Inputs.FirstOrDefault();
            Cable.SelectedItem = devices.Outputs.FirstOrDefault(d => d.Id == outId) ?? devices.Outputs.FirstOrDefault();
        }
        catch (Exception ex)
        {
            Input.ItemsSource = null;
            Cable.ItemsSource = null;
            failure = Explain(ex);
        }
        finally { _loading = false; }
        if (_closed || _closing) return;
        if (resume != null && _resumeEnabled)
        {
            if (failure == null && resume.Matches(Input.SelectedItem as Device, Cable.SelectedItem as Device,
                    _audio.Identity, _saved ? _sample : null))
            {
                RestoreStream(resume);
                await Run(Job.Stream);
                return;
            }
            NotifyUser(Tr("ResumeSkipped"));
        }
        if (failure == null && Cable.SelectedItem is Device { Id: UsbAudio.Id, NeedsSetup: false })
            await Run(Job.Connect);
        else
            Idle(failure, failure != null);
    }

    private void Cancel()
    {
        if (_job == Job.Stream) { _live?.Detach(); EndStream(_closing); }
        _current?.Cancel();
        ReadyControls();
        ShowStatus(new(Tr("Stopping"), Tr("Releasing")));
    }

    private async Task Run(Job job)
    {
        var mic = Input.SelectedItem as Device;
        bool connecting = job == Job.Connect;
        if (_current != null || _loading || (!connecting && mic == null)) return;
        using var cts = new CancellationTokenSource();
        _current = cts;
        _job = job;
        ReadyControls();
        ShowStatus(connecting ? new(Tr("Connecting"), Tr("ConnectingSilent"))
            : new(Tr("Preparing"), Tr("PreparingMic")));
        using var live = job == Job.Stream ? new LiveStream() : null;
        _live = live;
        var request = CreateRequest(job);
        live?.Change(request);
        string? message = null;
        bool error = false;
        double previewMs = 0;
        void Notify(Update v)
        {
            if (job == Job.Test && v.TimeMs > 0) previewMs = v.TimeMs;
            Dispatcher.UIThread.Post(() =>
            {
                if (cts != _current || cts.IsCancellationRequested) return;
                if (v.Applied != null && !ReferenceEquals(v.Applied, live?.Current)) return;
                if (job == Job.Stream && v.Sending && (!_sending || _switching))
                {
                    _switching = false;
                    ConfirmStream(v.Applied ?? request);
                    ReadyControls();
                }
                else if (v.Sending && !IsVisible) return;
                ShowStatus(v);
            });
        }
        try
        {
            var fresh = await Task.Run(() => _audio.Run(request, Notify, cts.Token));
            if (fresh != null)
            {
                if (cts.IsCancellationRequested) Array.Clear(fresh);
                else
                {
                    ForgetSample();
                    _sample = fresh;
                    _sampleMic = mic!.Id;
                    message = Tr("Enrolled");
                }
            }
            else if (job == Job.Test)
            {
                int budget = request.Isolate ? request.BlockMs : 10;
                string advice = previewMs < .93 * budget ? Tr("PreviewNotSaved")
                    : request.Isolate && request.BlockMs == 40 ? Tr("TryStandard")
                    : request.Isolate && request.BlockMs == 80 ? Tr("TryEco")
                    : Tr("CpuHigh");
                message = Tr("PreviewDone", previewMs, budget, advice);
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        catch (Exception ex) { message = Explain(ex); error = true; }
        finally
        {
            if (cts.IsCancellationRequested && !error)
                message = job == Job.Stream ? Tr("TurnedOff") : Tr("Canceled");
            if (job == Job.Stream) EndStream(_closing);
            _live = null;
            _switching = false;
            _current = null;
            Idle(message, error);
            if (_closing) Close();
            else if (!IsVisible && _updateAvailable && DesktopSettings.Read("AutoInstall")) _ = Update(false);
        }
    }

    internal static string Explain(Exception ex)
    {
        Exception cause = ex.GetBaseException();
        if (cause is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
            return Tr("DllFailed");
        if (cause is UnauthorizedAccessException || cause.HResult == unchecked((int)0x80070005))
            return Tr("PrivacySettings");
        if (cause is COMException)
            return Tr("FormatFailed", cause.HResult);
        if (cause is FileNotFoundException || cause.Message.Contains("NO_SUCHFILE"))
            return Tr("FilesMissing");
        return cause.Message.Length < 165 ? cause.Message : cause.Message[..165] + "…";
    }

    private async Task Help()
    {
        var guide = new Window
        {
            Icon = this.Icon, Title = Tr("GuideTitle"), Width = 552, Height = 658, MinWidth = 410, MinHeight = 320,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var stack = new StackPanel { Margin = new Thickness(24), Spacing = 15 };
        guide.Content = new ScrollViewer { Content = stack };
        void Line(string text, bool title = false) => stack.Children.Add(new TextBlock
        {
            Text = text, TextWrapping = TextWrapping.Wrap, FontSize = title ? 19 : 14,
            FontWeight = title ? FontWeight.SemiBold : FontWeight.Normal
        });
        void Link(string label, string url)
        {
            var button = new Button { Content = label, Padding = new Thickness(12, 7) };
            button.Click += (_, _) =>
            {
                try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
                catch { Line(url); }
            };
            stack.Children.Add(button);
        }
        Line(Tr("VirtualHeading"), true);
        Line(Tr("SupportedWindows"));
        Line(Tr("UsbIdTitle"), true);
        Line(Tr("UsbRules"));
        var editor = new UsbIdEditor(_audio) { IsEnabled = !Streaming };
        if (Streaming) Line(Tr("UsbStop"));
        stack.Children.Add(editor);
        Link(Tr("UsbTerms"), "https://github.com/tsuyoshi-otake/sumi-mic#usb-id");
        if (!Streaming && !UsbAudio.Installed)
        {
            Line(Tr("DriverInfo"));
            Line(Tr("DriverWarning"));
            var install = new Button { Content = Tr("AddVirtual"), Padding = new Thickness(16, 9) };
            var result = new TextBlock { TextWrapping = TextWrapping.Wrap };
            install.Click += async (_, _) =>
            {
                install.IsEnabled = false;
                result.Text = Tr("CheckDriver");
                var status = await DriverSetup.Install();
                result.Text = DriverSetup.Message(status);
                install.IsEnabled = status is DriverSetup.Result.Cancelled or DriverSetup.Result.Failed;
            };
            stack.Children.Add(install);
            stack.Children.Add(result);
        }
        Link(Tr("OfficialUsb"), DriverSetup.Release);
        Line(Tr("AfterSetup"));
        Line(Tr("ChatSettings"), true);
        Line(Tr("ChatHelp"));
        Line(Tr("DiscordPath"));
        Line(Tr("TeamsPath"));
        Line(Tr("QuitWarning"));
        Line(Tr("CableTitle"), true);
        Line(Tr("CableHelp"));
        Line(Tr("DllTitle"));
        Link(Tr("RuntimeLink"), "https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist");
        _dialog = true;
        try { await guide.ShowDialog(this); }
        finally { _dialog = false; }
        if (!_closed) await Scan();
    }
}
