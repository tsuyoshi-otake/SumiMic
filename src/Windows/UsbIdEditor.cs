using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using SumiMic.Core;

namespace SumiMic;

// Also available to portable users, who never see the installer's ID page.
internal sealed class UsbIdEditor : StackPanel
{
    internal readonly TextBox Vid = new() { Watermark = "VID", Width = 86 };
    internal readonly TextBox Pid = new() { Watermark = "PID", Width = 86 };
    internal readonly Button Save = new() { Content = Tr("Save") };
    internal readonly Button Clear = new() { Content = Tr("Clear") };
    internal readonly TextBlock Status = new() { TextWrapping = TextWrapping.Wrap };

    internal UsbIdEditor(IAudio audio)
    {
        Spacing = 6;
        AutomationProperties.SetName(Vid, Tr("Vid"));
        AutomationProperties.SetName(Pid, Tr("Pid"));
        Children.Add(new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { Vid, Pid, Save, Clear }
        });
        Children.Add(Status);

        void ShowCurrent()
        {
            Vid.Text = audio.Identity?.Vid.ToString("X4") ?? "";
            Pid.Text = audio.Identity?.Pid.ToString("X4") ?? "";
            Clear.IsEnabled = audio.Identity != null;
            Status.Text = audio.Identity == null ? Tr("Unset")
                : Tr("SavedId", audio.Identity);
        }

        void Apply(UsbIdentity? value)
        {
            try
            {
                audio.SetIdentity(value);
                ShowCurrent();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                Status.Text = Tr("IdSaveFailed");
            }
        }

        Save.Click += (_, _) =>
        {
            if (UsbIdentity.Parse($"{Vid.Text}:{Pid.Text}") is { } identity) Apply(identity);
            else Status.Text = Tr("IdInvalid");
        };
        Clear.Click += (_, _) => Apply(null);
        ShowCurrent();
    }
}
