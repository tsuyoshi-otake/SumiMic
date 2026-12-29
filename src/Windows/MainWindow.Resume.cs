using Avalonia.Threading;
using SumiMic.Core;

namespace SumiMic;

public sealed partial class MainWindow
{
    private readonly IResumeStore? _resumeStore;
    private bool _resumeEnabled = DesktopSettings.Read("ResumeSending", true);
    private bool _sending, _resuming;
    private StreamResume? _activeStream;
    private readonly DispatcherTimer _saveLevels = new() { Interval = TimeSpan.FromMilliseconds(300) };

    private StreamResume? TakeResume()
    {
        try
        {
            var last = _resumeStore?.Take();
            return _resumeEnabled ? last : null;
        }
        catch (Exception)
        {
            NotifyUser("前回の送信設定を読み込めないため、自動再開を見送りました。");
            return null;
        }
    }

    private void RestoreStream(StreamResume last)
    {
        _resuming = true;
        Modes(last.Noise, last.Voice);
        if (last.Voice) Separation.SelectedIndex = (int)(last.MultiTalker ? VoiceSeparation.MultiTalker :
            last.OverlapFocus ? VoiceSeparation.Focus : VoiceSeparation.Standard);
        Block.SelectedIndex = last.BlockMs switch { 40 => 1, 160 => 2, _ => 0 };
        Strength.Value = last.Strength;
        Gain.Value = last.Gain;
        AutoLevel.IsChecked = last.AutoLevel;
    }

    private void ResumeChanged(bool enabled)
    {
        _resumeEnabled = enabled;
        RememberStream();
        UpdateResumeHint();
    }

    private void ConfirmStream(Request request)
    {
        _sending = true;
        if (!request.Isolate || _saved)
        {
            _activeStream = new(request.InputId, request.OutputId!,
                request.OutputId == UsbAudio.Id ? _audio.Identity?.ToString() : null,
                request.Isolate, request.ReduceNoise, request.Isolate ? StreamResume.Profile(request.Voice!) : null,
                request.BlockMs, (int)Strength.Value, (int)Gain.Value, _autoLevel,
                request.Separation == VoiceSeparation.Focus, request.Separation == VoiceSeparation.MultiTalker, request.Unfiltered);
            RememberStream();
        }
    }

    // Capture live volume and mute edits, without writing on every audio frame.
    private void LevelsChanged()
    {
        if (!_resumeEnabled || _activeStream == null) return;
        if (Gain.Value == 0) RememberStream();
        else _saveLevels.Start();
    }

    private void RememberStream()
    {
        _saveLevels.Stop();
        if (_resumeStore == null) return;
        if (_activeStream != null)
            _activeStream = _activeStream with { Strength = (int)Strength.Value, Gain = (int)Gain.Value, AutoLevel = _autoLevel };
        try { _resumeStore.Write(_resumeEnabled ? _activeStream : null); }
        catch (Exception)
        {
            // Never leave an earlier, possibly unmuted configuration armed.
            try { _resumeStore.Write(null); }
            catch (Exception)
            {
                try { DesktopSettings.Write("ResumeSending", false); }
                catch (Exception) { }
                _resumeEnabled = false;
                NotifyUser("送信設定を消去できませんでした。次回起動前にマイクをミュートしてください。");
                return;
            }
            NotifyUser("送信状態を保存できなかったため、次回は手動で送信してください。");
        }
    }

    private void EndStream(bool exiting)
    {
        _saveLevels.Stop();
        if (_sending)
        {
            // Shutting down must not turn a successful stream into an explicit stop.
            if (!exiting) _activeStream = null;
            RememberStream();
        }
        _activeStream = null;
        _sending = _resuming = false;
    }

    private void UpdateResumeHint()
    {
        ResumeHint.IsVisible = _resumeEnabled && (_current == null || _job == Job.Stream);
        ResumeHint.Text = _voice && !_saved
            ? "自動再開には、登録した声をこの PC に保存してください。"
            : !_voice && !_noise ? "送信したまま終了すると、次回もフィルターなしで自動再開します。"
            : _resuming && _sending ? "前回の送信を再開しました。「送信を停止」で次回もオフになります。"
            : "送信したまま終了すると、次の起動時に自動で送信を再開します。";
    }
}
