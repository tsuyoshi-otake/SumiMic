using SumiMic.Core;

namespace SumiMic;

internal static class ModelGuide
{
    internal static (string Name, string Description) Voice(VoiceSeparation mode) => mode switch
    {
        VoiceSeparation.Standard => ("VoxLock v2", Tr("StandardDescription")),
        VoiceSeparation.Focus => (Tr("FocusName"), Tr("FocusDescription")),
        VoiceSeparation.MultiTalker => ("VoxLock Multi-talker", Tr("MultiDescription")),
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };
}
