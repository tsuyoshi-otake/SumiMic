using System.Runtime.InteropServices;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

// Compare the actual serialized files. Algebraic equivalence alone does not
// guarantee that ORT will perform floating-point reductions in the same order.
static class VoiceParity
{
    private static InferenceSession Open(string path, bool memoryPattern)
    {
        using var options = new SessionOptions
        {
            InterOpNumThreads = 1, IntraOpNumThreads = 1,
            EnableMemoryPattern = memoryPattern
        };
        options.AddSessionConfigEntry("session.use_memory_mapped_ort_model", "1");
        options.AddSessionConfigEntry("session.use_ort_model_bytes_for_initializers", "1");
        return new InferenceSession(path, options);
    }

    public static void Check(string baseline, string optimized, bool memoryPattern)
    {
        using var before = Open(baseline, true);
        using var after = Open(optimized, memoryPattern);
        using var run = new RunOptions();
        var random = new Random(179);
        OrtValue Sample(params long[] shape)
        {
            var value = OrtValue.CreateAllocatedTensorValue(OrtAllocator.DefaultInstance, TensorElementType.Float, shape);
            foreach (ref float x in value.GetTensorMutableDataAsSpan<float>()) x = random.NextSingle() - .5f;
            return value;
        }

        using var profile = Sample(257, 376);
        using var key = Sample(32, 2, 64, 298);
        using var value = Sample(32, 2, 298, 64);
        using var h = Sample(6, 32, 256);
        using var c = Sample(6, 32, 256);
        string[] inputs = ["wav", "enroll_n", "k", "v", "h", "c"];
        string[] outputs = ["frames", "h_out", "c_out"];
        foreach (int ms in new[] { 40, 80, 160 })
        {
            h.GetTensorMutableDataAsSpan<float>().Clear();
            c.GetTensorMutableDataAsSpan<float>().Clear();
            for (int i = 0; i < 5; i++)
            {
                using var wave = Sample(1, ms * 16 + (i == 0 ? 256 : 384));
                if (i == 2) wave.GetTensorMutableDataAsSpan<float>().Clear();
                OrtValue[] block = [wave, profile, key, value, h, c];
                using var expected = before.Run(run, inputs, block, outputs);
                using var actual = after.Run(run, inputs, block, outputs);
                for (int j = 0; j < outputs.Length; j++)
                {
                    var a = expected[j].GetTensorDataAsSpan<float>();
                    var b = actual[j].GetTensorDataAsSpan<float>();
                    if (!MemoryMarshal.AsBytes(a).SequenceEqual(MemoryMarshal.AsBytes(b)) ||
                        b.ContainsAnyExceptInRange(float.MinValue, float.MaxValue))
                        throw new InvalidDataException($"{Path.GetFileName(optimized)} mismatch at {ms} ms, block {i}, {outputs[j]}");
                }
                actual[1].GetTensorDataAsSpan<float>().CopyTo(h.GetTensorMutableDataAsSpan<float>());
                actual[2].GetTensorDataAsSpan<float>().CopyTo(c.GetTensorMutableDataAsSpan<float>());
            }
        }
        Console.WriteLine($"{Path.GetFileName(optimized)} frames and recurrent states bit-identical at 40/80/160 ms");
    }
}
