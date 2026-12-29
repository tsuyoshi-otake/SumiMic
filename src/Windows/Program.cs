using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("SumiMic.ViewCheck")]
namespace SumiMic;

public sealed class App : Application
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Called only for the microphone option on the interactive setup page.
        if (args is [DriverSetup.Argument])
            return (int)DriverSetup.Install().GetAwaiter().GetResult();
        return AppBuilder.Configure<App>().UseWin32().UseSkia().StartWithClassicDesktopLifetime(args);
    }
    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Light;
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow(new WindowsAudio());
        base.OnFrameworkInitializationCompleted();
    }
}
