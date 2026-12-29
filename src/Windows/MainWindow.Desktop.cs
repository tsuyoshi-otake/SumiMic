using Avalonia.Controls;
using Avalonia.Threading;

namespace SumiMic;

public sealed partial class MainWindow
{
    private TrayIcon? _tray;
    private NativeMenuItem? _stop;
    private DispatcherTimer? _schedule;
    private readonly CancellationTokenSource _lifetime = new();
    private bool _updating, _updateAvailable, _dialog;
    private PreferencesWindow? _settings;

    internal void EnableDesktop(bool background)
    {
        var show = new NativeMenuItem("SumiMic を開く");
        _stop = new NativeMenuItem("送信を停止") { IsEnabled = false };
        var exit = new NativeMenuItem("終了");
        show.Click += (_, _) => RestoreWindow();
        _stop.Click += (_, _) => { if (_current != null && _job == Job.Stream) Cancel(); };
        exit.Click += (_, _) => ExitApp();
        _tray = new TrayIcon
        {
            Icon = Icon, ToolTipText = "SumiMic　待機中", IsVisible = true,
            Menu = new NativeMenu { Items = { show, _stop, new NativeMenuItemSeparator(), exit } }
        };
        _tray.Clicked += (_, _) => RestoreWindow();
        if (background)
        {
            ShowInTaskbar = false;
            ShowActivated = false;
        }
        bool first = true;
        Opened += (_, _) =>
        {
            if (!first) return;
            first = false;
            if (background) Hide();
            ReleaseUpdater.CleanUp();
            _schedule = new DispatcherTimer { Interval = TimeSpan.FromHours(12) };
            _schedule.Tick += async (_, _) => await Update(false);
            _schedule.Start();
            _ = Update(false);
        };
        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty && WindowState == WindowState.Minimized && _tray != null)
                Dispatcher.UIThread.Post(() => { if (!_closed && WindowState == WindowState.Minimized) MinimizeToTray(); });
        };
    }

    private void UpdateTray(string status)
    {
        if (_tray == null) return;
        _tray.ToolTipText = "SumiMic　" + status;
        _stop!.IsEnabled = _current != null && _job == Job.Stream && !_current.IsCancellationRequested;
    }

    private void MinimizeToTray()
    {
        if (_current != null && _job is (Job.Enroll or Job.Test)) Cancel();
        Hide();
        if (_updateAvailable && DesktopSettings.Read("AutoInstall")) _ = Update(false);
    }

    internal void RestoreWindow()
    {
        if (_closed || _closing) return;
        ShowInTaskbar = true;
        ShowActivated = true;
        WindowState = WindowState.Normal;
        if (!IsVisible) Show();
        Activate();
        _settings?.Activate();
    }

    private void ExitApp()
    {
        _closing = true;
        Close();
    }

    private void ReleaseDesktop()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
        _schedule?.Stop();
        _tray?.Dispose();
        _tray = null;
    }

    private async Task ShowSettings()
    {
        if (_dialog || _closed) return;
        _dialog = true;
        try
        {
            _settings = new PreferencesWindow { Icon = Icon };
            _settings.ResumeChanged += ResumeChanged;
            await _settings.ShowDialog(this);
        }
        finally { _dialog = false; _settings = null; }
    }

    private void NotifyUser(string message)
    {
        if (_closed) return;
        Notice.Text = message;
        NoticeBox.IsVisible = message.Length > 0;
    }

    private bool IdleForUpdate => !_closing && !_closed && !_loading && _current == null &&
        !_dialog && (_sample == null || _saved);

    private async Task Update(bool manual)
    {
        if (_closed || _updating || (!manual && !DesktopSettings.Read("CheckUpdates", true))) return;
        if (manual && !IdleForUpdate)
        {
            NotifyUser(_sample != null && !_saved ? "更新前に、一時登録した声を保存または削除してください。"
                : "音声処理を停止してから更新してください。");
            return;
        }
        _updating = true;
        UpdateNow.IsEnabled = false;
        if (manual) NotifyUser("GitHub で最新バージョンを確認しています。");
        try
        {
            var token = _lifetime.Token;
            var asset = await ReleaseUpdater.Check(token);
            if (_closed) return;
            _updateAvailable = asset != null;
            UpdateNow.Classes.Set("chosen", _updateAvailable);
            if (asset == null)
            {
                if (manual) NotifyUser($"最新版を使用しています。SumiMic {ReleaseUpdater.Current}");
                return;
            }
            bool CanApply() => IdleForUpdate && (manual || (!IsVisible && DesktopSettings.Read("CheckUpdates", true)
                && DesktopSettings.Read("AutoInstall")));
            if (!CanApply())
            {
                NotifyUser($"SumiMic {asset.Version} が利用できます。待機中に「アップデート」を押してください。");
                return;
            }
            var progress = new Progress<int>(n =>
            {
                if (_updating) NotifyUser($"SumiMic {asset.Version} をダウンロード中　{n}%　確認後にアプリを再起動します。");
            });
            await ReleaseUpdater.DownloadAndStart(asset, progress, CanApply, !IsVisible, token);
            ExitApp();
        }
        catch (InvalidOperationException)
        {
            NotifyUser("更新を保留しました。待機中にもう一度お試しください。");
        }
        catch (Exception ex)
        {
            if (manual || _updateAvailable) NotifyUser(ex is InvalidDataException
                ? "更新ファイルの取得先または SHA-256 を確認できないため、更新を中止しました。"
                : "更新できませんでした。ネットワークと空き容量を確認して再度お試しください。");
        }
        finally
        {
            _updating = false;
            if (!_closed) UpdateNow.IsEnabled = !_loading && _current == null;
        }
    }
}
