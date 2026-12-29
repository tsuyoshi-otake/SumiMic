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
        public override string ToString() => "DSP　" + DspSupport.Name(Mode);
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
            catch (Exception) { NotifyUser("保存済みの声を読み込めません。再登録または削除を選んでください。"); }
            if (Screens.ScreenFromWindow(this) is { } screen)
                Height = Math.Min(Height, Math.Max(MinHeight, screen.WorkingArea.Height / screen.Scaling - 55));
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
        UseGpu.IsChecked = DesktopSettings.Read("UseGpu");
        UseGpu.IsCheckedChanged += (_, _) =>
        {
            SettingsChanged();
            try { DesktopSettings.Write("UseGpu", UseGpu.IsChecked == true); }
            catch (Exception) { NotifyUser("GPU の設定を保存できませんでした。"); }
        };
        SimdPicker.SelectionChanged += (_, _) => SettingsChanged();
        Bypass.Click += (_, _) =>
        {
            if (_voice || _noise) Modes(false, false);
            else Modes(_previousNoise, _previousVoice);
        };
        NoiseMode.Click += (_, _) => Modes(!_noise, _voice);
        VoiceMode.Click += (_, _) => Modes(_noise, !_voice);
        foreach (var mode in Enum.GetValues<VoiceSeparation>())
        {
            var item = (ComboBoxItem)Separation.Items[(int)mode]!;
            var (name, description) = ModelGuide.Voice(mode);
            ToolTip.SetTip(item, $"{name}　{description}");
            Avalonia.Automation.AutomationProperties.SetHelpText(item, description);
        }
        Separation.SelectedIndex = (int)DesktopSettings.ReadSeparation();
        ShowModelDetails();
        Separation.SelectionChanged += (_, _) =>
        {
            ShowModelDetails();
            SettingsChanged();
            if (_loading || (_resuming && !_sending)) return;
            try { DesktopSettings.WriteSeparation(SelectedSeparation); }
            catch (Exception) { NotifyUser("声の重なり対策の設定を保存できませんでした。"); }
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
            catch (Exception) { Idle("保存済みの声を削除できませんでした。ファイルの権限を確認してください。", true); return; }
            ForgetSample();
            Idle("声の見本を削除しました。");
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

    private VoiceSeparation SelectedSeparation => Separation.SelectedIndex switch
    {
        1 => VoiceSeparation.Focus,
        2 => VoiceSeparation.MultiTalker,
        _ => VoiceSeparation.Standard
    };

    private void ShowModelDetails()
    {
        FilterOptions.Spacing = _voice && _noise ? 6 : 10;
        ModelDetails.IsVisible = _voice || _noise;
        UseGpu.IsVisible = _voice;
        VoiceGuide.IsVisible = _voice;
        NoiseGuide.IsVisible = _noise;
        var (name, description) = ModelGuide.Voice(SelectedSeparation);
        VoiceModel.Text = name;
        VoiceDescription.Text = description;
        Avalonia.Automation.AutomationProperties.SetHelpText(Separation, $"{name}　{description}");
        NoiseDescription.Text = _voice
            ? "声を抽出した後に、打鍵音や空調音を抑えます。"
            : "打鍵音や空調音を抑えます。人の声は区別しません。";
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
        AutoValue.Text = Gain.Value == 0 ? "ミュート" : !_autoLevel ? "手動で調整"
            : db is float value ? $"補正 {value:+0.0;-0.0;0.0} dB"
            : "小さな声を上げ、大きな声を抑えます";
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
                NotifyUser("声の見本をこの PC に保存しました。");
            }
            else Idle("声の見本をこの Windows ユーザー用に暗号化して保存しました。");
        }
        catch (Exception) { NotifyUser("声を保存できませんでした。今回だけ利用します。"); }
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
            NotifyUser("声の登録が必要です。送信を停止して「自分の声だけを残す」を選び、声を4秒登録してください。現在の送信は続いています。");
            return;
        }
        if ((_noise || _voice) && !noise && !voice)
            (_previousNoise, _previousVoice) = (_noise, _voice);
        _noise = NoiseOptions.IsVisible = NoiseTick.IsVisible = noise;
        _voice = VoiceOptions.IsVisible = VoiceTick.IsVisible = voice;
        NoiseMode.Classes.Set("chosen", noise);
        VoiceMode.Classes.Set("chosen", voice);
        bool raw = !voice && !noise;
        FilterTitle.Text = raw ? "フィルターなし" : "ノイズ除去モード";
        Bypass.Content = raw ? "フィルターを戻す" : "フィルターをオフ";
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
        bool ready = !_loading && _current == null;
        bool needsVoice = mic && _voice && _sample == null;
        bool canSend = mic && !needsVoice;
        bool editable = ready || Streaming;
        UpdateNow.IsEnabled = editable && !_updating;
        Input.IsEnabled = editable && mic && !_refreshing;
        Cable.IsEnabled = editable && route != null && !_refreshing;
        Refresh.IsEnabled = editable && !_refreshing;
        Setup.IsEnabled = editable;
        Bypass.IsEnabled = NoiseMode.IsEnabled = VoiceMode.IsEnabled = editable;
        UseGpu.IsEnabled = editable && _voice;
        SimdPicker.IsEnabled = Block.IsEnabled = Separation.IsEnabled = editable;
        NoiseOptions.IsEnabled = AutoLevel.IsEnabled = Gain.IsEnabled = editable;
        Enroll.IsEnabled = ready && mic;
        Forget.IsEnabled = ready;
        SaveVoice.IsEnabled = SaveHiddenVoice.IsEnabled = editable;
        SaveVoice.Content = _store?.Exists == true ? "保存分を更新" : "このPCに保存";
        SaveVoice.IsVisible = _store != null && _sample != null && !_saved;
        SaveHiddenVoice.IsVisible = !_voice && SaveVoice.IsVisible;
        SaveHiddenVoice.Content = _store?.Exists == true ? "一時登録した声で保存分を更新" : "一時登録した声をこのPCに保存";
        Forget.IsVisible = _sample != null || _store?.Exists == true;
        VoiceText.Text = _sample == null ? "静かな場所で、自分の声を4秒録音します。"
            : _saved ? "登録済み　このPCに保存済み" : _store?.Exists == true ? "一時登録中　前の見本は保存済み" : "一時登録中　終了時に消去";
        Enroll.Content = _sample == null ? "声を4秒登録" : "再登録";
        Preview.IsEnabled = ready && canSend;
        Preview.Content = _voice && SelectedSeparation != VoiceSeparation.Standard ? "4秒録音して比較" : "4秒録音して試聴";
        Start.IsEnabled = !_loading && _current?.IsCancellationRequested != true && (_current != null || setup || mic);
        Start.Classes.Set("stopping", _current != null);
        UpdateResumeHint();
        Start.Content = _current != null ? _job == Job.Stream ? "送信を停止" : "キャンセル"
            : needsVoice ? "声を4秒登録" : setup ? "仮想マイクの準備" : "送信を開始";
        if (setup)
            DiscordHint.Text = "「接続手順」で USBip と USB ID を設定します。";
        else if (route?.Id == UsbAudio.Id)
            DiscordHint.Text = _audio.ConnectedMic is string name ? $"Teams / Discord のマイク　→　{name}"
                : _current != null && _job is (Job.Connect or Job.Stream) ? "Windows のマイクを確認しています。"
                : "未接続です。「デバイスを再検出」で再接続します。";
        else
        {
            string dest = (route?.Name.Split('(')[0].Trim() ?? "").Replace(" Input", " Output", StringComparison.OrdinalIgnoreCase);
            if (!dest.Contains("Output", StringComparison.OrdinalIgnoreCase)) dest = "CABLE Output";
            DiscordHint.Text = $"Teams / Discord のマイク　→　{dest}";
        }
    }

    private void Idle(string? detail = null, bool error = false)
    {
        ReadyControls();
        string? text = Input.SelectedItem == null ? "マイクを接続して「デバイスを再検出」を押してください。"
            : _voice && _sample == null ? "自分の声を先に登録してください。"
            : Cable.SelectedItem is not Device { NeedsSetup: false } ? "「仮想マイクの準備」から設定してください。試聴はそのまま使えます。"
            : !_voice && !_noise ? "フィルターなしで使えます。出力音量100%でマイクの音をそのまま送ります。"
            : _voice && SelectedSeparation == VoiceSeparation.MultiTalker ? "標準 → 多人数AI の順で比較できます。本人が黙る場面も試してください。"
            : _voice && SelectedSeparation == VoiceSeparation.Focus ? "「4秒録音して比較」で同じ録音を標準、従来の対策の順に再生します。"
            : _voice && _noise ? "声を抽出してから環境音を抑えます。音が途切れたら片方をオフにしてください。"
            : Cable.SelectedItem is Device { Id: UsbAudio.Id } && _audio.ConnectedMic != null
                ? "仮想マイクは接続済みです。「送信を開始」を押すまで無音です。"
            : "「4秒録音して試聴」で、送信せずに自分の声を確認できます。";
        ShowStatus(new(error ? "停止しました" : "待機中", detail ?? text), error);
    }

    private void ShowStatus(Update info, bool error = false)
    {
        string status = info.Sending && !_voice && !_noise ? "送信中・フィルターなし" : info.DisplayStatus;
        if (StateLabel.Text != status) UpdateTray(status);
        StateLabel.Text = status;
        ShowCorrection(info.Sending ? info.CorrectionDb : null);
        Dot.Classes.Set("error", error);
        Dot.Classes.Set("live", info.Sending && !error);
        Dot.Classes.Set("busy", _current != null && !info.Sending && !error);
        Message.Classes.Set("error", error);
        Message.Text = info.Detail;
        Timing.Text = info.Sending
            ? $"処理 {info.TimeMs:F1} / {info.BudgetMs} ms　再生待ち {info.QueuedMs} ms　音切れ {info.Gaps} 回"
            : info.TimeMs > 0 ? $"平均処理 {info.TimeMs:F1} ms" : "48 kHz    /    モノラル";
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
        ShowStatus(new("確認中", "オーディオデバイスを確認しています。"));
        string? old = resume?.InputId ?? (Input.SelectedItem as Device)?.Id ?? _sampleMic;
        string? outId = resume?.OutputId ?? (Cable.SelectedItem as Device)?.Id;
        string? failure = null;
        try
        {
            var devices = await Task.Run(_audio.List);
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
            NotifyUser("自動再開を見送りました。前回のマイク、出力先、保存した声を確認し、手動で送信してください。");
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
        ShowStatus(new("停止中", "音声デバイスを解放しています。"));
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
        ShowStatus(connecting ? new("接続中", "無音の仮想マイクを Windows に接続しています。")
            : new("準備中", "マイクを準備しています。"));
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
                    message = "声を登録しました。試聴してから送信を開始できます。";
                }
            }
            else if (job == Job.Test)
            {
                int budget = request.Isolate ? request.BlockMs : 10;
                string advice = previewMs < .93 * budget ? "試聴の録音は保存されていません。"
                    : request.Isolate && request.BlockMs == 40 ? "音切れ対策に「標準　80 ms」を試してください。"
                    : request.Isolate && request.BlockMs == 80 ? "音切れ対策に「省CPU　160 ms」を試してください。"
                    : "音切れの可能性があります。CPU 負荷を下げてください。";
                message = $"試聴完了　平均 {previewMs:F1} ms / {budget} ms　{advice}";
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        catch (Exception ex) { message = Explain(ex); error = true; }
        finally
        {
            if (cts.IsCancellationRequested && !error)
                message = job == Job.Stream ? "送信を停止しました。" : "キャンセルしました。";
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
            return "DLL を読み込めません。ZIP をすべて展開し、接続手順から Visual C++ x64 を確認してください。";
        if (cause is UnauthorizedAccessException || cause.HResult == unchecked((int)0x80070005))
            return "Windows のプライバシー設定でデスクトップアプリのマイク使用を許可してください。";
        if (cause is COMException)
            return $"デバイスを再検出してください。Windows 側で入出力を 48 kHz に設定すると改善する場合があります。({cause.HResult:X8})";
        if (cause is FileNotFoundException || cause.Message.Contains("NO_SUCHFILE"))
            return "必要なファイルが見つかりません。ZIP をフォルダーごと展開してください。";
        return cause.Message.Length < 165 ? cause.Message : cause.Message[..165] + "…";
    }

    private async Task Help()
    {
        var guide = new Window
        {
            Icon = this.Icon, Title = "SumiMic  /  接続手順", Width = 552, Height = 658, MinWidth = 410, MinHeight = 320,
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
        Line("SumiMic 仮想マイク（試験版）", true);
        Line("Windows 10（1903 以降）と 11 の x64 用です。VB-CABLE は不要です。セットアップで仮想マイクも選んだ場合は、再起動の案内を確認してください。");
        Line("仮想マイクの USB ID", true);
        Line("セットアップで指定した値を使います。変更するときは、使用権のある VID と PID を半角の16進数で各4桁入力してください。共有の試験用 ID は個人テスト専用です。ほかの機器との重複に注意してください。");
        var editor = new UsbIdEditor(_audio) { IsEnabled = !Streaming };
        if (Streaming) Line("USB ID の変更やドライバーの追加には送信の停止が必要です。");
        stack.Children.Add(editor);
        Link("USB ID の設定と利用条件 ↗", "https://github.com/tsuyoshi-otake/SumiMic#usb-id");
        if (!Streaming && !UsbAudio.Installed)
        {
            Line("付属の USBip 0.9.8.1 の仮想 USB ドライバー、接続ツールと Visual C++ ランタイムを追加します。管理者の承認が必要です。先に復元ポイントを作成し、会社の PC では管理者の許可を確認してください。");
            Line("導入中は USB 3.0 ハブが再起動し、接続機器が一時的に切れます。ファイル転送・通話・録音を終えてから開始してください。");
            var install = new Button { Content = "仮想マイクを追加する（USBip）", Padding = new Thickness(16, 9) };
            var result = new TextBlock { TextWrapping = TextWrapping.Wrap };
            install.Click += async (_, _) =>
            {
                install.IsEnabled = false;
                result.Text = "USBip を確認しています。発行元を確認して管理者の承認を行ってください。";
                var status = await DriverSetup.Install();
                result.Text = DriverSetup.Message(status);
                install.IsEnabled = status is DriverSetup.Result.Cancelled or DriverSetup.Result.Failed;
            };
            stack.Children.Add(install);
            stack.Children.Add(result);
        }
        Link("USBip 公式リリースと注意事項 ↗", DriverSetup.Release);
        Line("設定後にこの画面を閉じると、SumiMic が無音の仮想マイクを接続します。出力先が別の場合は「SumiMic 仮想マイク」を選んで「デバイスを再検出」を押してください。");
        Line("Discord と Teams の設定", true);
        Line("Windows の「サウンド」→「入力」に表示されたマイク名を選びます。通常は「マイク (SumiMic)」です。USBip は接続用のソフトです。通話アプリに表示されない場合は、マイクの一覧を開き直してください。声を届けるには「送信を開始」を押します。");
        Line("Discord　ユーザー設定 → 音声・ビデオ → 入力デバイス");
        Line("Teams　設定 → デバイス → マイク。会議中はマイク横のメニューでも選べます。");
        Line("送信停止後の仮想マイクは無音です。アプリを閉じると仮想マイクが消え、通話アプリが他のマイクに切り替わる場合があります。終了前に通話をミュートしてください。");
        Line("既存の VB-CABLE を使う場合", true);
        Line("出力先を CABLE Input に、Discord / Teams のマイクを CABLE Output にします。USBip の導入は不要です。");
        Line("DLL エラーが出る場合");
        Link("Microsoft Visual C++ 再頒布可能パッケージの案内 ↗", "https://learn.microsoft.com/ja-jp/cpp/windows/latest-supported-vc-redist");
        _dialog = true;
        try { await guide.ShowDialog(this); }
        finally { _dialog = false; }
        if (!_closed) await Scan();
    }
}
