using System.Runtime.Intrinsics.X86;

namespace SumiMic.Core;

// Only the native DSP is selectable. ONNX Runtime dispatches its own kernels.
public enum DspMode { Auto, Sse2, Avx2, Avx512 }

public static class DspSupport
{
    // IsSupported covers both the processor and enabled OS vector state.
    // The 512-bit kernels also use the AVX2 implementation of small FFT stages.
    public static bool Supports(DspMode mode) => mode switch
    {
        DspMode.Auto or DspMode.Sse2 => Sse2.IsSupported,
        DspMode.Avx2 => Avx2.IsSupported,
        DspMode.Avx512 => Avx2.IsSupported && Avx512F.IsSupported,
        _ => false
    };

    public static DspMode Best => Supports(DspMode.Avx512) ? DspMode.Avx512 :
        Supports(DspMode.Avx2) ? DspMode.Avx2 : DspMode.Sse2;

    public static string Name(DspMode mode) => mode switch
    {
        DspMode.Sse2 => "SSE2",
        DspMode.Avx2 => "AVX2",
        DspMode.Avx512 => "AVX-512",
        DspMode.Auto => Tr("AutoDsp", Name(Best)),
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };
}
