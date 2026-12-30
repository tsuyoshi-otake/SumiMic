using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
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
        var show = new NativeMenuItem(Tr("Open"));
        _stop = new NativeMenuItem(Tr("MicOff")) { IsEnabled = false };
        var exit = new NativeMenuItem(Tr("Exit"));
        show.Click += (_, _) => RestoreWindow();
        _stop.Click += (_, _) => { if (_current != null && _job == Job.Stream) Cancel(); };
        exit.Click += (_, _) => ExitApp();
        _tray = new TrayIcon
        {
            Icon = Icon, ToolTipText = Tr("TrayReady"), IsVisible = true,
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
        _tray.ToolTipText = Tr("TrayPrefix") + status;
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
            _settings.LanguageChanged += RefreshLanguage;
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

    internal Func<CancellationToken, Task<ReleaseAsset?>> CheckRelease { get; init; } = ReleaseUpdater.Check;
    internal Func<ReleaseAsset, IProgress<int>, Func<bool>, bool, CancellationToken, Task> InstallRelease { get; init; }
        = ReleaseUpdater.DownloadAndStart;

    private async Task<bool> ConfirmLiveUpdate(Version version)
    {
        var prompt = new Window
        {
            Title = Tr("UpdateTitle"), Icon = Icon, Width = 450, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var later = new Button { Name = "Later", Content = Tr("Later"), IsCancel = true };
        var install = new Button { Name = "Install", Content = Tr("Restart"), Classes = { "primary" } };
        later.Click += (_, _) => prompt.Close(false);
        install.Click += (_, _) => prompt.Close(true);
        prompt.Content = new StackPanel
        {
            Margin = new Thickness(22), Spacing = 14,
            Children =
            {
                new TextBlock { Text = Tr("AskUpdate", version), TextWrapping = TextWrapping.Wrap, FontSize = 17, FontWeight = FontWeight.SemiBold },
                new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    Text = Tr("UpdateLive")
                        + " " + (_resumeEnabled ? Tr("UpdateResume") : Tr("UpdateManual"))
                },
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 10, Children = { later, install } }
            }
        };
        _dialog = true;
        try { return await prompt.ShowDialog<bool>(this); }
        finally { _dialog = false; }
    }

    private async Task Update(bool manual)
    {
        if (_closed || _closing || _updating || (!manual && !DesktopSettings.Read("CheckUpdates", true))) return;
        if (manual && (_loading || _dialog || (_current != null && !Streaming))) return;
        _updating = true;
        UpdateNow.IsEnabled = false;
        if (manual) NotifyUser(Tr("UpdateChecking"));
        try
        {
            var token = _lifetime.Token;
            var asset = await CheckRelease(token);
            if (_closed) return;
            _updateAvailable = asset != null;
            UpdateNow.Classes.Set("chosen", _updateAvailable);
            if (asset == null)
            {
                if (manual) NotifyUser(Tr("UpToDate", ReleaseUpdater.Current));
                return;
            }
            if (_sample != null && !_saved)
            {
                NotifyUser(Tr("SaveBeforeUpdate", asset.Version));
                return;
            }
            // Consent applies only to this live send. Starting a different one
            // while downloading must never cause an unannounced interruption.
            var approved = manual && Streaming ? _live : null;
            bool CanApply() => !_closing && !_closed && !_loading && !_dialog && !_switching &&
                (_sample == null || _saved) && (_current == null || (Streaming && _live == approved)) &&
                (manual || (!IsVisible && DesktopSettings.Read("CheckUpdates", true) && DesktopSettings.Read("AutoInstall")));
            if (!CanApply())
            {
                NotifyUser(Tr("Available", asset.Version));
                return;
            }
            if (approved != null && !await ConfirmLiveUpdate(asset.Version))
            {
                NotifyUser(Tr("Postponed"));
                return;
            }
            if (!CanApply()) throw new InvalidOperationException();
            var progress = new Progress<int>(n =>
            {
                if (_updating) NotifyUser(Tr("Download", asset.Version, n));
            });
            await InstallRelease(asset, progress, CanApply, !IsVisible, token);
            ExitApp();
        }
        catch (InvalidOperationException)
        {
            NotifyUser(Tr("UpdateChanged"));
        }
        catch (Exception ex)
        {
            if (manual || _updateAvailable) NotifyUser(ex is InvalidDataException
                ? Tr("UpdateInvalid")
                : Tr("UpdateFailed"));
        }
        finally
        {
            _updating = false;
            if (!_closed) UpdateNow.IsEnabled = !_loading && (_current == null || Streaming);
        }
    }
}
