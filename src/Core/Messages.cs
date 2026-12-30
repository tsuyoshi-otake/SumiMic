global using static SumiMic.Core.Messages;
using System.Globalization;
using System.Text.Json;

namespace SumiMic.Core;

internal static class Messages
{
    // One immutable snapshot for the UI and audio workers. Never load files
    // or take a lock in the audio callback when switching languages.
    private static volatile IReadOnlyDictionary<string, string> _texts = Load("ja");

    internal static IReadOnlyDictionary<string, string> Load(string language)
    {
        using var stream = typeof(Messages).Assembly.GetManifestResourceStream($"SumiMic.Locales.{language}.json")
            ?? throw new InvalidDataException(language);
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
            ?? throw new InvalidDataException(language);
    }

    internal static void Use(IReadOnlyDictionary<string, string> texts) => _texts = texts;
    internal static string Tr(string key) => _texts[key];
    internal static string Tr(string key, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, Tr(key), args);
}
