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
        bool gpu = (_voice || _noise) && job is (Job.Test or Job.Stream) && _gpus.Enabled;
        return new Request(job, connecting ? "" : ((Device)Input.SelectedItem!).Id,
            job is Job.Stream or Job.Connect ? (Cable.SelectedItem as Device)?.Id : null, !connecting && _voice, !connecting && _voice ? _sample : null,
            Block.SelectedIndex switch { 1 => 40, 2 => 160, _ => 80 }, _strength, _gain, _autoLevel,
            () => (Volatile.Read(ref _strength), Volatile.Read(ref _gain), Volatile.Read(ref _autoLevel)),
            (SimdPicker.SelectedItem as DspChoice)?.Mode ?? DspMode.Auto, ReduceNoise: _noise,
            Separation: _voice && job is (Job.Test or Job.Stream) ? SelectedSeparation : VoiceSeparation.Standard,
            Live: _live, UseGpu: gpu, Adapter: gpu ? _gpus.Selected : null);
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
            NotifyUser(Tr("KeepRoute"));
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
        ShowStatus(new(Tr("Switching"), Tr("SwitchingHint")));
    }

    private async Task RefreshDevices()
    {
        var live = _live!;
        _refreshing = true;
        ReadyControls();
        try
        {
            var devices = await Task.Run(_audio.List);
            var gpus = await Task.Run(() => _audio.Gpus(_gpus.Enabled));
            if (!Streaming || live != _live) return;
            var input = devices.Inputs.FirstOrDefault(d => d.Id == live.Current.InputId);
            var output = devices.Outputs.FirstOrDefault(d => d.Id == live.Current.OutputId && !d.NeedsSetup);
            if (input == null || output == null)
            {
                NotifyUser(Tr("RescanFailed"));
                return;
            }
            _selecting = true;
            Input.ItemsSource = devices.Inputs;
            Cable.ItemsSource = devices.Outputs;
            Input.SelectedItem = input;
            Cable.SelectedItem = output;
            var previous = _gpus.Selected;
            SetGpus(gpus with { Preferred = _gpus.Preferred });
            _selecting = false;
            if (_gpus.Enabled && (_voice || _noise) && previous != _gpus.Selected) SettingsChanged();
            NotifyUser(Tr("Rescanned"));
        }
        catch (Exception ex) { NotifyUser(Explain(ex)); }
        finally
        {
            _selecting = _refreshing = false;
            if (!_closed) ReadyControls();
        }
    }
}
