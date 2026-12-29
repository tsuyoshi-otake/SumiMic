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

    private static readonly IBrush ErrorDot = Brush.Parse("#FF8A80"), ActiveDot = Brush.Parse("#67EBB6"),
        BusyDot = Brush.Parse("#F1C567"), IdleDot = Brush.Parse("#A3B5CC"),
        ErrorText = Brush.Parse("#FFB8AD"), NormalText = Brush.Parse("#D1DFF1");
    private readonly IAudio _audio;
    private bool _voice, _loading, _closing;
    private CancellationTokenSource? _current;
    private Job _job;
    private float[]? _sample;
    private float _strength = 1, _gain = 1;
    private bool _autoLevel = true;

    public MainWindow() : this(new WindowsAudio()) { }

    internal MainWindow(IAudio audio)
    {
        _audio = audio;
        InitializeComponent();
        DspMode[] modes = [DspMode.Auto, DspMode.Avx512, DspMode.Avx2, DspMode.Sse2];
        SimdPicker.ItemsSource = modes.Where(DspSupport.Supports).Select(m => new DspChoice(m)).ToArray();
        SimdPicker.SelectedIndex = 0;
        Opened += async (_, _) =>
        {
            if (Screens.ScreenFromWindow(this) is { } screen)
                Height = Math.Min(Height, Math.Max(MinHeight, screen.WorkingArea.Height / screen.Scaling - 55));
            await Scan();
        };
        Refresh.Click += async (_, _) => await Scan();
        Input.SelectionChanged += (_, _) => { if (!_loading) Idle(); };
        Cable.SelectionChanged += (_, _) => { if (!_loading) Idle(); };
        NoiseMode.Click += (_, _) => Mode(false);
        VoiceMode.Click += (_, _) => Mode(true);
        Strength.ValueChanged += (_, _) => Levels();
        Gain.ValueChanged += (_, _) => Levels();
        AutoLevel.IsCheckedChanged += (_, _) =>
        {
            Volatile.Write(ref _autoLevel, AutoLevel.IsChecked == true);
            ShowCorrection(null);
        };
        Enroll.Click += async (_, _) => await Run(Job.Enroll);
        Forget.Click += (_, _) => { ForgetSample(); Idle("声の見本を削除しました。"); };
        Preview.Click += async (_, _) => await Run(Job.Test);
        Start.Click += async (_, _) =>
        {
            if (_current != null) { Cancel(); return; }
            if (Cable.SelectedItem == null) { await Help(); return; }
            if (_voice && _sample == null) { await Run(Job.Enroll); return; }
            await Run(Job.Stream);
        };
        Setup.Click += async (_, _) => await Help();
        Closing += (_, e) =>
        {
            if (_current != null) { _closing = true; e.Cancel = true; Cancel(); }
            else ForgetSample();
        };
        Idle();
    }

    private void Levels()
    {
        Volatile.Write(ref _strength, (float)Strength.Value / 100);
        Volatile.Write(ref _gain, (float)Gain.Value / 100);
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

    private void ForgetSample()
    {
        if (_sample != null) Array.Clear(_sample);
        _sample = null;
    }

    private void Mode(bool chosen)
    {
        _voice = chosen;
        NoiseOptions.IsVisible = NoiseTick.IsVisible = !chosen;
        VoiceOptions.IsVisible = VoiceTick.IsVisible = chosen;
        NoiseMode.Classes.Set("chosen", !chosen);
        VoiceMode.Classes.Set("chosen", chosen);
        Idle();
    }

    private void ReadyControls()
    {
        bool mic = Input.SelectedItem is Device;
        bool cable = Cable.SelectedItem is Device;
        bool ready = !_loading && _current == null;
        bool canSend = mic && (!_voice || _sample != null);
        Input.IsEnabled = ready && mic;
        Cable.IsEnabled = ready && cable;
        Setup.IsEnabled = Refresh.IsEnabled = NoiseMode.IsEnabled = VoiceMode.IsEnabled = ready;
        SimdPicker.IsEnabled = Block.IsEnabled = ready;
        NoiseOptions.IsEnabled = AutoLevel.IsEnabled = Gain.IsEnabled = ready || (_current != null && _job == Job.Stream);
        Enroll.IsEnabled = ready && mic;
        Forget.IsEnabled = ready;
        Forget.IsVisible = _sample != null;
        VoiceText.Text = _sample == null ? "静かな場所で自分の声だけを録音します。" : "登録済み　アプリを終了すると消去します。";
        Enroll.Content = _sample == null ? "声を4秒登録" : "再登録";
        Preview.IsEnabled = ready && canSend;
        Start.IsEnabled = !_loading && (_current != null || !cable || mic);
        Start.Classes.Set("stopping", _current != null);
        Start.Content = _current != null ? _job == Job.Stream ? "送信を停止" : "キャンセル"
            : !cable ? "VB-CABLE の接続手順" : _voice && _sample == null ? "声を登録する" : "送信を開始";
        var output = (Cable.SelectedItem as Device)?.Name.Split('(')[0].Trim();
        string discord = output?.Replace(" Input", " Output", StringComparison.OrdinalIgnoreCase) ?? "";
        if (!discord.Contains("Output", StringComparison.OrdinalIgnoreCase)) discord = "CABLE Output";
        DiscordHint.Text = cable ? $"Discord の入力デバイス　→　{discord}" : "VB-CABLE のインストール後に再検出してください。";
    }

    private void Idle(string? detail = null, bool error = false)
    {
        ReadyControls();
        string? text = Input.SelectedItem == null ? "マイクを接続して「デバイスを再検出」を押してください。"
            : _voice && _sample == null ? "VoxLock を使うには、先に声を登録してください。"
            : Cable.SelectedItem == null ? "仮想ケーブルが未接続です。送信前の試聴はできます。"
            : _voice ? "VoxLock は他の話者の声を完全には除去できない場合があります。"
            : "「4秒録音して試聴」で、送信せずに自分の声を確認できます。";
        ShowStatus(new(error ? "停止しました" : "待機中", detail ?? text), error);
    }

    private void ShowStatus(Update info, bool error = false)
    {
        StateLabel.Text = info.Status;
        ShowCorrection(info.Sending ? info.CorrectionDb : null);
        Dot.Fill = error ? ErrorDot : info.Sending ? ActiveDot : _current != null ? BusyDot : IdleDot;
        Message.Foreground = error ? ErrorText : NormalText;
        Message.Text = info.Text;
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

    private async Task Scan()
    {
        if (_loading || _current != null) return;
        _loading = true;
        ReadyControls();
        ShowStatus(new("確認中", "オーディオデバイスを確認しています。"));
        string? old = (Input.SelectedItem as Device)?.Id, outId = (Cable.SelectedItem as Device)?.Id;
        string? failure = null;
        try
        {
            var devices = await Task.Run(_audio.List);
            Input.ItemsSource = devices.Inputs;
            Cable.ItemsSource = devices.Cables;
            Input.SelectedItem = devices.Inputs.FirstOrDefault(d => d.Id == old)
                ?? devices.Inputs.FirstOrDefault(d => d.Id == devices.Preferred)
                ?? devices.Inputs.FirstOrDefault();
            Cable.SelectedItem = devices.Cables.FirstOrDefault(d => d.Id == outId) ?? devices.Cables.FirstOrDefault();
        }
        catch (Exception ex)
        {
            Input.ItemsSource = null;
            Cable.ItemsSource = null;
            failure = Explain(ex);
        }
        finally { _loading = false; Idle(failure, failure != null); }
    }

    private void Cancel()
    {
        _current?.Cancel();
        Start.IsEnabled = false;
        ShowStatus(new("停止中", "音声デバイスを解放しています。"));
    }

    private async Task Run(Job job)
    {
        if (_current != null || _loading || Input.SelectedItem is not Device mic) return;
        using var cts = new CancellationTokenSource();
        _current = cts;
        _job = job;
        ReadyControls();
        ShowStatus(new("準備中", "マイクを準備しています。"));
        var request = new Request(job, mic.Id, (Cable.SelectedItem as Device)?.Id, _voice, _sample,
            Block.SelectedIndex switch { 1 => 40, 2 => 160, _ => 80 }, _strength, _gain, _autoLevel,
            () => (Volatile.Read(ref _strength), Volatile.Read(ref _gain), Volatile.Read(ref _autoLevel)),
            (SimdPicker.SelectedItem as DspChoice)?.Mode ?? DspMode.Auto);
        string? message = null;
        bool error = false;
        double previewMs = 0;
        void Notify(Update v)
        {
            if (job == Job.Test && v.TimeMs > 0) previewMs = v.TimeMs;
            Dispatcher.UIThread.Post(() =>
            {
                if (cts == _current && !cts.IsCancellationRequested) ShowStatus(v);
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
            _current = null;
            Idle(message, error);
            if (_closing) Close();
        }
    }

    private static string Explain(Exception ex)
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
            Title = "SumiMic  /  接続手順", Width = 512, Height = 500, MinWidth = 410, MinHeight = 320,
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
        Line("Discord で使うには", true);
        Line("1.  VB-CABLE を公式サイトから入手し、ZIP を展開します。VBCABLE_Setup_x64.exe を管理者として実行し、Install Driver を選んで再起動します。");
        Link("VB-Audio 公式サイトを開く ↗", "https://vb-audio.com/Cable/");
        Line("2.  Windows の既定の出力はヘッドホンのままにします。SumiMic の入力にマイク、出力先に CABLE Input を選び、送信を開始します。");
        Line("3.  Discord のユーザー設定 → 音声・ビデオで入力デバイスを CABLE Output に設定し、マイクテストを行います。出力はヘッドホンのままにします。");
        Line("二重処理を避けるため、まず Discord のノイズ抑制と、設定にあれば自動ゲイン調整をオフにして試してください。");
        Line("DLL エラーが出る場合");
        Link("Microsoft Visual C++ 再頒布可能パッケージの案内 ↗", "https://learn.microsoft.com/ja-jp/cpp/windows/latest-supported-vc-redist");
        await guide.ShowDialog(this);
        await Scan();
    }
}
