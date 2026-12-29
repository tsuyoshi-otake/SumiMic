using Microsoft.ML.OnnxRuntime;

// Run only at build time. Stay below ALL to avoid CPU-dependent NCHWc
// layouts. Use the exact same ORT version as the shipped runtime.
if (args.Length < 2) throw new ArgumentException("Expected output folder and ONNX files");
Directory.CreateDirectory(args[0]);
bool verifyVoice = args[1] == "--voice-references";
foreach (string file in args.Skip(verifyVoice ? 3 : 1))
    Pack(file, Path.Combine(args[0], Path.ChangeExtension(Path.GetFileName(file), ".ort")));
if (verifyVoice)
{
    foreach (string name in new[] { "chunk_int8", "multi_chunk_int8" })
    {
        string baseline = Path.Combine(args[0], "reference.ort");
        Pack(Path.Combine(args[2], name + ".onnx"), baseline);
        VoiceParity.Check(baseline, Path.Combine(args[0], name + ".ort"), memoryPattern: name == "chunk_int8");
        File.Delete(baseline);
        string gpu = Path.Combine(args[0], name.Replace("chunk_int8", "voice_gpu") + ".onnx");
        if (File.Exists(gpu)) VoiceParity.Check(Path.Combine(args[0], name + ".ort"), gpu, false, gpuExport: true);
    }
}

static void Pack(string file, string packed)
{
    using var options = new SessionOptions
    {
        InterOpNumThreads = 1, IntraOpNumThreads = 1,
        OptimizedModelFilePath = packed,
        GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_EXTENDED
    };
    options.AddSessionConfigEntry("session.save_model_format", "ORT");
    using var original = new InferenceSession(file, options);
    using var check = new SessionOptions { InterOpNumThreads = 1, IntraOpNumThreads = 1 };
    check.AddSessionConfigEntry("session.use_memory_mapped_ort_model", "1");
    check.AddSessionConfigEntry("session.use_ort_model_bytes_for_initializers", "1");
    using var mapped = new InferenceSession(packed, check);
    if (!original.InputNames.SequenceEqual(mapped.InputNames) || !original.OutputNames.SequenceEqual(mapped.OutputNames))
        throw new InvalidDataException("Changed inference interface for " + file);
    Console.WriteLine($"Verified ORT model {Path.GetFileName(packed)}");
}
