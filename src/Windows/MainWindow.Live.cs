using SumiMic.Core;

namespace SumiMic;

public sealed partial class MainWindow
{
    private LiveStream? _live;
    private bool _switching, _refreshing, _selecting;
    private bool _previousNoise, _previousVoice = true;
    private bool Streaming => _sending && _live != null && _current is { IsCancellationRequested: false };

    private Request CreateRequest(Job job)
    {
        bool connecting = job == Job.Connect;
        return new Request(job, connecting ? "" : ((Device)Input.SelectedItem!).Id,
            job is Job.Stream or Job.Connect ? (Cable.SelectedItem as Device)?.Id : null, !connecting && _voice, !connecting && _voice ? _sample : null,
            Block.SelectedIndex switch { 1 => 40, 2 => 160, _ => 80 }, _strength, _gain, _autoLevel,
            () => (Volatile.Read(ref _strength), Volatile.Read(ref _gain), Volatile.Read(ref _autoLevel)),
            (SimdPicker.SelectedItem as DspChoice)?.Mode ?? DspMode.Auto, ReduceNoise: _noise,
            Separation: _voice && job is (Job.Test or Job.Stream) ? SelectedSeparation : VoiceSeparation.Standard,
            Live: _live, UseGpu: _voice && job is (Job.Test or Job.Stream) && UseGpu.IsChecked == true);
    }

    private void SettingsChanged()
    {
        if (_loading || _selecting) return;
        if (_current == null) { Idle(); return; }
        if (!Streaming) return;
        if (Cable.SelectedItem is not Device { NeedsSetup: false })
        {
            _selecting = true;
            try { Cable.SelectedItem = Cable.Items.OfType<Device>().First(d => d.Id == _live!.Current.OutputId); }
            finally { _selecting = false; }
            NotifyUser("仮想マイクの準備が必要です。元の出力先で送信を続けます。");
            return;
        }
        if (Input.SelectedItem is not Device) return;
        var next = CreateRequest(Job.Stream);
        _switching = true;
        _live!.Change(next);
        // A stale device or bypass setting must never be resumed if loading fails.
        _activeStream = null;
        RememberStream();
        ReadyControls();
        ShowStatus(new("切り替え中", "新しい設定の準備ができるまで、出力を一時的にミュートしています。"));
    }

    private async Task RefreshDevices()
    {
        var live = _live!;
        _refreshing = true;
        ReadyControls();
        try
        {
            var devices = await Task.Run(_audio.List);
            if (!Streaming || live != _live) return;
            var input = devices.Inputs.FirstOrDefault(d => d.Id == live.Current.InputId);
            var output = devices.Outputs.FirstOrDefault(d => d.Id == live.Current.OutputId && !d.NeedsSetup);
            if (input == null || output == null)
            {
                NotifyUser("送信中の機器を再検出できませんでした。ほかの機器には切り替えていません。");
                return;
            }
            _selecting = true;
            Input.ItemsSource = devices.Inputs;
            Cable.ItemsSource = devices.Outputs;
            Input.SelectedItem = input;
            Cable.SelectedItem = output;
            NotifyUser("デバイスを再検出しました。使用中のマイクと出力先は変わりません。");
        }
        catch (Exception ex) { NotifyUser(Explain(ex)); }
        finally
        {
            _selecting = _refreshing = false;
            if (!_closed) ReadyControls();
        }
    }
}
