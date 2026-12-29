using SumiMic.Core;

namespace SumiMic;

internal static class ModelGuide
{
    internal static (string Name, string Description) Voice(VoiceSeparation mode) => mode switch
    {
        VoiceSeparation.Standard => ("VoxLock v2", "普段の通話向け。登録した声を残し、周囲の話し声を抑えます。"),
        VoiceSeparation.Focus => ("VoxLock v2 ＋ 補正", "声の高さを手がかりに、重なった別の声をさらに抑えます。"),
        VoiceSeparation.MultiTalker => ("VoxLock Multi-talker", "同時に話す声を分離します。似た声は取り違えることがあります。"),
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };
}
