using Avalonia.Controls;

namespace SumiMic;

public sealed partial class MainWindow
{
    private sealed record GpuChoice(string? Id, string Label)
    {
        public override string ToString() => Label;
    }

    private GpuOptions _gpus = new(false, null, []);
    private bool _loadingGpu, _bindingGpu;

    private void BindGpu()
    {
        UseGpu.IsCheckedChanged += async (_, _) =>
        {
            if (_bindingGpu || _loading) return;
            bool enabled = UseGpu.IsChecked == true;
            _gpus = _gpus with { Enabled = enabled };
            try { DesktopSettings.Write("UseGpu", enabled); }
            catch (Exception) { NotifyUser(Tr("SaveGpuFailed")); }
            if (enabled && _gpus.Adapters.Length == 0)
            {
                _loadingGpu = true;
                ReadyControls();
                try
                {
                    var detected = await Task.Run(() => _audio.Gpus(true));
                    if (_closed || _closing) return;
                    SetGpus(detected with { Preferred = _gpus.Preferred });
                }
                finally { _loadingGpu = false; }
            }
            ReadyControls();
            SettingsChanged();
        };
        GpuPicker.SelectionChanged += (_, _) =>
        {
            if (_bindingGpu || GpuPicker.SelectedItem is not GpuChoice item || _gpus.Preferred == item.Id) return;
            var previous = _gpus.Selected;
            bool removeMissing = previous == null && _gpus.Preferred != null;
            _gpus = _gpus with { Preferred = item.Id };
            try { DesktopSettings.WriteGpuAdapter(item.Id); }
            catch (Exception) { NotifyUser(Tr("SaveGpuFailed")); }
            if (removeMissing) SetGpus(_gpus);
            else ToolTip.SetTip(GpuPicker, item.Label);
            if (previous != _gpus.Selected) SettingsChanged();
        };
    }

    private void SetGpus(GpuOptions options)
    {
        _gpus = options;
        _bindingGpu = true;
        try
        {
            UseGpu.IsChecked = options.Enabled;
            string automatic = Tr("GpuAuto", options.Adapters.FirstOrDefault()?.Name ?? "CPU");
            var items = new List<GpuChoice> { new(null, automatic) };
            foreach (var gpu in options.Adapters)
                items.Add(new(gpu.Id, $"GPU {gpu.Index}  ·  {gpu.Name}"));
            if (options.Preferred != null && options.Selected == null)
                items.Add(new(options.Preferred, Tr("GpuMissing")));
            GpuPicker.ItemsSource = items;
            GpuPicker.SelectedItem = items.Single(c => c.Id == options.Preferred);
            ToolTip.SetTip(GpuPicker, GpuPicker.SelectedItem.ToString());
        }
        finally { _bindingGpu = false; }
    }
}
