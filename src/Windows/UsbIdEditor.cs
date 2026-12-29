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
    internal readonly Button Save = new() { Content = "保存" };
    internal readonly Button Clear = new() { Content = "設定を消去" };
    internal readonly TextBlock Status = new() { TextWrapping = TextWrapping.Wrap };

    internal UsbIdEditor(IAudio audio)
    {
        Spacing = 6;
        AutomationProperties.SetName(Vid, "ベンダー ID（VID）");
        AutomationProperties.SetName(Pid, "製品 ID（PID）");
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
            Status.Text = audio.Identity == null ? "未設定です。声の登録と試聴には USB ID は不要です。"
                : $"保存済みの USB ID　{audio.Identity}";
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
                Status.Text = "USB ID を保存できませんでした。ユーザー設定の書き込み権限を確認してください。";
            }
        }

        Save.Click += (_, _) =>
        {
            if (UsbIdentity.Parse($"{Vid.Text}:{Pid.Text}") is { } identity) Apply(identity);
            else Status.Text = "0～9、A～F で各4桁を入力してください。VID の 0000 と FFFF は使えません。";
        };
        Clear.Click += (_, _) => Apply(null);
        ShowCurrent();
    }
}
