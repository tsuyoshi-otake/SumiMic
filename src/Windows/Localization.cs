global using static SumiMic.Core.Messages;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using SumiMic.Core;

namespace SumiMic;

internal static class Localization
{
    internal static readonly (string Code, string Name)[] Languages =
    [
        ("ja", "日本語"), ("en", "English"), ("zh", "简体中文"), ("ko", "한국어"),
        ("es", "Español"), ("vi", "Tiếng Việt"), ("th", "ไทย"), ("fr", "Français"),
        ("de", "Deutsch"), ("ru", "Русский")
    ];

    internal static string Preference { get; private set; } = "";
    private static ResourceDictionary? _resources;

    internal static string Resolve(string? preference, CultureInfo system)
    {
        if (Languages.Any(l => l.Code == preference)) return preference!;
        string code = system.TwoLetterISOLanguageName;
        return Languages.Any(l => l.Code == code) ? code : "en";
    }

    internal static void Apply(string? preference)
    {
        string code = Resolve(preference, CultureInfo.CurrentUICulture);
        var texts = Messages.Load(code);
        var resources = new ResourceDictionary();
        foreach (var (key, value) in texts) resources["Ui." + key] = value;
        Preference = code == preference ? code : "";
        Messages.Use(texts);
        var merged = Application.Current!.Resources.MergedDictionaries;
        if (_resources == null) merged.Add(resources);
        else merged[merged.IndexOf(_resources)] = resources;
        _resources = resources;
    }
}

public sealed partial class MainWindow
{
    private void RefreshLanguage()
    {
        // Refresh display names without changing the route or restarting the filters.
        _selecting = true;
        try
        {
            // Avalonia caches the text displayed when a list is closed.
            foreach (var picker in new[] { Block, Separation })
            {
                int index = picker.SelectedIndex;
                picker.SelectedIndex = -1;
                picker.SelectedIndex = index;
            }
            SetGpus(_gpus);
            var dsp = SimdPicker.SelectedIndex;
            SimdPicker.ItemsSource = SimdPicker.Items.Cast<DspChoice>().Select(x => new DspChoice(x.Mode)).ToArray();
            SimdPicker.SelectedIndex = dsp;
            if (Cable.Items.OfType<Device>().Any(d => d.Id == UsbAudio.Id))
            {
                var output = Cable.SelectedIndex;
                Cable.ItemsSource = Cable.Items.Cast<Device>().Select(d => d.Id == UsbAudio.Id
                    ? UsbAudio.Route(!d.NeedsSetup || UsbAudio.Installed, _audio.Identity) : d).ToArray();
                Cable.SelectedIndex = output;
            }
        }
        finally { _selecting = false; }
        DescribeModes();
        DescribeFilters();
        ShowModelDetails();
        if (_tray?.Menu is { } menu)
        {
            ((NativeMenuItem)menu.Items[0]).Header = Tr("Open");
            _stop!.Header = Tr("MicOff");
            ((NativeMenuItem)menu.Items[3]).Header = Tr("Exit");
        }
        if (_current == null && !_loading && !Message.Classes.Contains("error")) Idle();
        else ReadyControls();
    }
}
