using Avalonia.Controls;
using Avalonia.Threading;
using SumiMic.Core;

namespace SumiMic;

// This setup-only window has no path to Job.Stream or Job.Connect.
public sealed partial class VoiceSetup : Window
{
    private readonly IAudio _audio;
    private readonly IVoiceStore _store;
    private readonly VoiceSeparation _separation = DesktopSettings.ReadSeparation();
    private VoiceProfile? _profile;
    private CancellationTokenSource? _running;
    private bool _closing, _scanning, _closed;
    internal bool Saved { get; private set; }

    public VoiceSetup() : this(new WindowsAudio(), new VoiceStore()) { }
    internal VoiceSetup(IAudio audio, IVoiceStore store)
    {
        InitializeComponent();
        _audio = audio;
        _store = store;
        var (name, description) = ModelGuide.Voice(_separation);
        PreviewModel.Text = Tr("PreviewModel", name, description);
        if (store.Exists)
        {
            Skip.Content = Tr("KeepPrevious");
            Keep.Content = Tr("OverwriteVoice");
        }
        Ready();
        Opened += async (_, _) => await Scan();
        Rescan.Click += async (_, _) => await Scan();
        Microphone.SelectionChanged += (_, _) =>
        {
            if (!_scanning) { Clear(); Ready(); Hint.Text = Tr("MicPrivacy"); }
        };
        Record.Click += async (_, _) =>
        {
            if (_running != null) _running.Cancel();
            else await Capture(Job.Enroll);
        };
        Listen.Click += async (_, _) => await Capture(Job.Test);
        Skip.Click += (_, _) => Close();
        Keep.Click += (_, _) =>
        {
            if (_profile == null || _running != null) return;
            try { store.Save(_profile); Saved = true; Close(); }
            catch (Exception) { Hint.Text = Tr("WriteFailed"); }
        };
        Closing += (_, e) =>
        {
            if (_running == null) return;
            _closing = e.Cancel = true;
            _running.Cancel();
        };
        Closed += (_, _) => { _closed = true; Clear(); (_audio as IDisposable)?.Dispose(); };
    }

    private void Clear()
    {
        if (_profile != null) Array.Clear(_profile.Sample);
        _profile = null;
    }

    private void Ready()
    {
        bool busy = _running != null;
        Rescan.IsEnabled = Microphone.IsEnabled = !busy && !_scanning;
        Record.IsEnabled = !_scanning && Microphone.SelectedItem is Device;
        Record.Content = busy ? Tr("Cancel") : _profile == null ? Tr("RecordVoice") : Tr("Retake");
        Record.Classes.Set("stopping", busy);
        Listen.IsEnabled = Keep.IsEnabled = !busy && !_scanning && _profile != null;
    }

    private async Task Scan()
    {
        _scanning = true;
        Ready();
        Hint.Text = Tr("CheckMic");
        var previous = (Microphone.SelectedItem as Device)?.Id;
        try
        {
            var list = await Task.Run(_audio.List);
            if (_closed) return;
            Microphone.ItemsSource = list.Inputs;
            Microphone.SelectedItem = list.Inputs.FirstOrDefault(m => m.Id == previous)
                ?? list.Inputs.FirstOrDefault(m => m.Id == list.Preferred) ?? list.Inputs.FirstOrDefault();
            if (_profile?.Microphone != (Microphone.SelectedItem as Device)?.Id) Clear();
            Hint.Text = Microphone.SelectedItem == null ? Tr("WizardConnect")
                : Tr("WizardTip");
        }
        catch (Exception ex) { Hint.Text = MainWindow.Explain(ex); }
        finally { _scanning = false; Ready(); }
    }

    private async Task Capture(Job job)
    {
        if (_running != null || _scanning || Microphone.SelectedItem is not Device mic ||
            job == Job.Test && _profile == null) return;
        using var cts = new CancellationTokenSource();
        _running = cts;
        Ready();
        Hint.Text = Tr("WizardWait");
        var request = new Request(job, mic.Id, null, true, job == Job.Test ? _profile?.Sample : null,
            80, 1, 1, true, () => (1, 1, true),
            Separation: _separation, Compare: false);
        void Show(Update info) => Dispatcher.UIThread.Post(() =>
        {
            if (_running != cts || cts.IsCancellationRequested) return;
            Hint.Text = info.DisplayStatus + "　" + info.Detail;
            Level.Value = Math.Clamp((20 * Math.Log10(Math.Max(info.Input, .001)) + 60) / 60, 0, 1);
        });
        try
        {
            var result = await Task.Run(() =>
            {
                var gpu = job == Job.Test ? _audio.Gpus() : null;
                var preview = gpu is { Enabled: true } ? request with { UseGpu = true, Adapter = gpu.Selected } : request;
                return _audio.Run(preview, Show, cts.Token);
            });
            if (cts.IsCancellationRequested)
            {
                if (result != null) Array.Clear(result);
                cts.Token.ThrowIfCancellationRequested();
            }
            if (result != null)
            {
                Clear();
                _profile = new(mic.Id, result);
                Hint.Text = Tr("WizardRecorded");
            }
            else Hint.Text = Tr("WizardListened");
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { Hint.Text = Tr("Canceled"); }
        catch (Exception ex) { Hint.Text = MainWindow.Explain(ex); }
        finally
        {
            _running = null;
            Level.Value = 0;
            Ready();
            if (_closing) Close();
        }
    }
}
