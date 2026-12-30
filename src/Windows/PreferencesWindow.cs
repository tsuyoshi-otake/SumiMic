using Avalonia;
using Avalonia.Controls;
using Avalonia.Styling;

namespace SumiMic;

public sealed partial class PreferencesWindow : Window
{
    internal event Action<bool>? ResumeChanged;

    internal event Action? LanguageChanged;

    private void SetUpLanguages()
    {
        var automatic = new ComboBoxItem { Content = Tr("SystemLanguage") };
        LanguagePicker.Items.Add(automatic);
        foreach (var language in Localization.Languages)
            LanguagePicker.Items.Add(new ComboBoxItem { Content = language.Name });
        int selected = Array.FindIndex(Localization.Languages, l => l.Code == Localization.Preference) + 1;
        LanguagePicker.SelectedIndex = selected;
        LanguagePicker.SelectionChanged += (_, _) =>
        {
            int index = LanguagePicker.SelectedIndex;
            if (index < 0 || index == selected) return;
            string code = index == 0 ? "" : Localization.Languages[index - 1].Code;
            try { DesktopSettings.WriteLanguage(code); }
            catch (Exception)
            {
                LanguagePicker.SelectedIndex = selected;
                Status.Text = Tr("SettingsFailed");
                return;
            }
            selected = index;
            Status.Text = "";
            Localization.Apply(code);
            automatic.Content = Tr("SystemLanguage");
            LanguageChanged?.Invoke();
        };
    }

    public PreferencesWindow()
    {
        InitializeComponent();
        SetUpLanguages();
        Build.Text = $"SumiMic {ReleaseUpdater.Current}";
        Dark.IsChecked = Application.Current!.RequestedThemeVariant != ThemeVariant.Light;
        Startup.IsChecked = DesktopSettings.Read("Startup");
        ResumeSending.IsChecked = DesktopSettings.Read("ResumeSending", true);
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
                    Status.Text = Tr("SettingsFailed");
                }
            };
        }
        Bind(Dark, "Light", on => Application.Current!.RequestedThemeVariant = on ? ThemeVariant.Dark : ThemeVariant.Light);
        Bind(Startup, "Startup");
        Bind(ResumeSending, "ResumeSending", on => ResumeChanged?.Invoke(on));
        Bind(CheckUpdates, "CheckUpdates", on =>
        {
            AutoInstall.IsEnabled = on;
            if (!on) AutoInstall.IsChecked = false;
        });
        Bind(AutoInstall, "AutoInstall");
    }
}
