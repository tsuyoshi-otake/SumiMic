using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("SumiMic.ViewCheck")]
namespace SumiMic;

public sealed partial class App : Application
{
    private static EventWaitHandle? _activate;

    [STAThread]
    public static int Main(string[] args)
    {
        if (args is [DriverSetup.Argument])
            return (int)DriverSetup.Install().GetAwaiter().GetResult();
        // The setup wizard runs only when the installer has closed the app.
        // A second desktop launch activates the existing tray instance.
        using var signal = args is ["--setup-voice"] ? null : OpenInstance(args);
        if (signal == null && args is not ["--setup-voice"]) return 0;
        _activate = signal;
        return AppBuilder.Configure<App>().UseWin32().UseSkia().StartWithClassicDesktopLifetime(args);
    }

    private static EventWaitHandle? OpenInstance(string[] args)
    {
        var signal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\SumiMic.ShowWindow", out bool first);
        if (first) return signal;
        if (args is not ["--tray"]) signal.Set();
        signal.Dispose();
        return null;
    }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        Localization.Apply(DesktopSettings.ReadLanguage());
        Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) =>
        {
            if (window.SizeToContent == SizeToContent.Manual && window.Screens.ScreenFromWindow(window) is { } screen)
                FitToWorkArea(window, screen.WorkingArea.Size.ToSize(screen.Scaling));
        });
        RequestedThemeVariant = DesktopSettings.Read("Light") ? ThemeVariant.Light : ThemeVariant.Dark;
    }

    // The window frame is fixed, but the scrollable content can be shorter
    // on a small display. Reserve space for the Windows borders and title bar.
    internal static void FitToWorkArea(Window window, Size area)
    {
        window.Width = Math.Min(window.Width, Math.Max(window.MinWidth, area.Width - 16));
        window.Height = Math.Min(window.Height, Math.Max(window.MinHeight, area.Height - 55));
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            if (desktop.Args is ["--setup-voice"])
            {
                var wizard = new VoiceSetup();
                desktop.MainWindow = wizard;
                desktop.Exit += (_, e) => e.ApplicationExitCode = wizard.Saved ? 0 : 2;
            }
            else
            {
                var main = new MainWindow();
                main.EnableDesktop(desktop.Args is ["--tray"]);
                desktop.MainWindow = main;
                if (_activate != null)
                {
                    var wait = ThreadPool.RegisterWaitForSingleObject(_activate,
                        (_, _) => Dispatcher.UIThread.Post(main.RestoreWindow), null, Timeout.Infinite, false);
                    desktop.Exit += (_, _) => wait.Unregister(null);
                }
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}
