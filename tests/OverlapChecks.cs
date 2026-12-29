using System.Runtime.InteropServices;
using SumiMic.Core;

// Optional, offline benchmark. The speech corpus is never packaged.
static class OverlapChecks
{
    public static void Render(string models, string folder, bool autoLevel)
    {
        var inputs = Directory.GetFiles(Path.Combine(folder, "set"), "*.mix");
        if (inputs.Length == 0) throw new InvalidDataException("No mixtures to evaluate");
        foreach (var separation in Enum.GetValues<VoiceSeparation>())
        {
            string destination = Path.Combine(folder, separation.ToString().ToLowerInvariant());
            Directory.CreateDirectory(destination);
            foreach (string path in inputs.Order())
            {
                string name = Path.GetFileNameWithoutExtension(path);
                float[] voice = Read(Path.ChangeExtension(path, ".voice"));
                float[] x = Read(path);
                using var filter = new VoxLock(models, voice, separation: separation);
                int n = filter.BlockSamples;
                // Warm both paths with silence, as in WindowsAudio.
                var silent = new float[n];
                var y = new float[((x.Length + n - 1) / n + 2) * n];
                for (int i = 0; i < 2; i++) filter.Process(silent, y.AsSpan(0, n), 1, 1, true);
                Array.Resize(ref x, y.Length);
                for (int i = 0; i < y.Length; i += n)
                    filter.Process(x.AsSpan(i, n), y.AsSpan(i, n), 1, 1, autoLevel);
                if (!y.All(float.IsFinite)) throw new InvalidDataException(name);
                File.WriteAllBytes(Path.Combine(destination, name), MemoryMarshal.AsBytes(y.AsSpan()));
                Console.WriteLine($"{destination} {name}");
            }
        }
    }

    private static float[] Read(string file) =>
        MemoryMarshal.Cast<byte, float>(File.ReadAllBytes(file)).ToArray();
}
