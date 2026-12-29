using Avalonia;
using Avalonia.Controls;
using Avalonia.Styling;

namespace SumiMic;

public sealed partial class PreferencesWindow : Window
{
    public PreferencesWindow()
    {
        InitializeComponent();
        Build.Text = $"SumiMic {ReleaseUpdater.Current}";
        Dark.IsChecked = Application.Current!.RequestedThemeVariant != ThemeVariant.Light;
        Startup.IsChecked = DesktopSettings.Read("Startup");
        CheckUpdates.IsChecked = DesktopSettings.Read("CheckUpdates", true);
        AutoInstall.IsEnabled = CheckUpdates.IsChecked == true;
        AutoInstall.IsChecked = AutoInstall.IsEnabled && DesktopSettings.Read("AutoInstall");
        Done.Click += (_, _) => Close();
        bool reverting = false;
        void Bind(CheckBox box, string key, Action<bool>? changed = null)
        {
            box.IsCheckedChanged += (_, _) =>
            {
                if (reverting) return;
                bool value = box.IsChecked == true;
                try
                {
                    DesktopSettings.Write(key, key == "Light" ? !value : value);
                    Status.Text = "";
                    changed?.Invoke(value);
                }
                catch (Exception)
                {
                    reverting = true;
                    box.IsChecked = !value;
                    reverting = false;
                    Status.Text = "設定を保存できませんでした。Windows の権限を確認してください。";
                }
            };
        }
        Bind(Dark, "Light", on => Application.Current!.RequestedThemeVariant = on ? ThemeVariant.Dark : ThemeVariant.Light);
        Bind(Startup, "Startup");
        Bind(CheckUpdates, "CheckUpdates", on =>
        {
            AutoInstall.IsEnabled = on;
            if (!on) AutoInstall.IsChecked = false;
        });
        Bind(AutoInstall, "AutoInstall");
    }
}
