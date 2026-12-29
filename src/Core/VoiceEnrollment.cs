using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace SumiMic.Core;

// One owner's read-only enrollment tensors, separate from the changing
// filters' audio and recurrent state. A live send joins its previous worker
// before borrowing these tensors on another worker. Never share across sends.
internal sealed class VoiceEnrollment : IDisposable
{
    private float[]? _sample;
    private string? _encoder;
    private int _threads;
    private OrtValue? _profile, _key, _value;
    internal bool IsEmpty => _profile == null;

    internal (OrtValue Profile, OrtValue Key, OrtValue Value) Get(string encoder, float[] sample, int threads)
    {
        // Registered samples are immutable for the lifetime of a send.
        // Match the encoder too: v2 and Multi-talker have the same shapes.
        if (_encoder == encoder && ReferenceEquals(_sample, sample) && _threads == threads)
            return (_profile!, _key!, _value!);

        Clear();
        try
        {
            using var enroll = new Network(encoder, threads, oneShot: true);
            _profile = Allocate(257, 376);
            _key = Allocate(32, 2, 64, 298);
            _value = Allocate(32, 2, 298, 64);
            enroll.Run(enroll.Prepare(["enroll"], [enroll.Bind(sample, 1, sample.Length)],
                ["enroll_n", "k", "v"], [_profile, _key, _value]));
            _sample = sample;
            _encoder = encoder;
            _threads = threads;
            return (_profile, _key, _value);
        }
        catch { Clear(); throw; }
    }

    private static OrtValue Allocate(params long[] shape) =>
        OrtValue.CreateAllocatedTensorValue(OrtAllocator.DefaultInstance, TensorElementType.Float, shape);

    internal void Clear()
    {
        _sample = null;
        _encoder = null;
        Release(ref _profile);
        Release(ref _key);
        Release(ref _value);
    }

    private static void Release(ref OrtValue? tensor)
    {
        if (tensor == null) return;
        tensor.GetTensorMutableDataAsSpan<float>().Clear();
        tensor.Dispose();
        tensor = null;
    }

    public void Dispose() => Clear();
}
