// AVX2 and AVX-512F kernels. Win64 volatile registers only. No FMA, DQ,
// BW or VL dependency. Every exit to the caller clears the upper lanes.
// The irregular 960-point input permutations share sm_pack and sm_mirror.

.macro FFT_WIDE suffix, vec, bytes
ENTRY sm_fft960_\suffix
    xor eax, eax
.Lfirst\@:
    // An independent sum and difference of two complex values per 128 bits.
    vmovups \vec\()0, [rcx+rax]
    vpermilpd \vec\()1, \vec\()0, 0x55
    vaddps \vec\()2, \vec\()0, \vec\()1
    vsubps \vec\()0, \vec\()0, \vec\()1
    vunpcklpd \vec\()0, \vec\()2, \vec\()0
    vmovups [rdx+rax], \vec\()0
    add eax, \bytes
    cmp eax, 7680
    jne .Lfirst\@
    xchg rcx, rdx
    // Do not cross a butterfly boundary in the two smallest stages.
    STAGE 2, 2, xmm, 16
    STAGE 4, 2, ymm, 32
    STAGE 8, 2, \vec, \bytes
    STAGE 16, 2, \vec, \bytes
    STAGE 32, 2, \vec, \bytes
    STAGE 64, 3, \vec, \bytes
    STAGE 192, 5, \vec, \bytes
    vzeroupper
    ret
.endm
FFT_WIDE avx2, ymm, 32
FFT_WIDE avx512, zmm, 64

// Extract the real parts from two adjacent interleaved complex vectors.
.p2align 4
.Levens:
    .long 0,2,4,6,8,10,12,14,16,18,20,22,24,26,28,30
.macro REAL_PART vec, delta
    vmovups \vec\()0, [rcx+rax*2+\delta]
.ifc \vec,ymm
    vshufps ymm0, ymm0, [rcx+rax*2+\delta+32], 0x88
    vpermpd ymm0, ymm0, 0xd8
.else
    vpermt2ps zmm0, zmm5, [rcx+rax*2+\delta+64]
.endif
.endm

.macro SYNTHESIS suffix, vec, bytes
ENTRY sm_dpdf_ola_\suffix
.ifc \vec,zmm
    vmovdqu32 zmm5, [rip+.Levens]
.endif
    xor eax, eax
.Ldpdf\@:
    REAL_PART \vec, 0
    vmulps \vec\()0, \vec\()0, [rdx+rax]
    vaddps \vec\()0, \vec\()0, [r8+rax]
    vmovups [r9+rax], \vec\()0
    REAL_PART \vec, 3840
    vmulps \vec\()0, \vec\()0, [rdx+rax+1920]
    vmovups [r8+rax], \vec\()0
    add eax, \bytes
    cmp eax, 1920
    jne .Ldpdf\@
    vzeroupper
    ret

ENTRY sm_vox_ola_\suffix
    xor eax, eax
.Lvox\@:
    vmovups \vec\()0, [rcx+rax]
    vmovups \vec\()1, [rcx+rax+512]
    vmovups \vec\()2, [rcx+rax+1024]
    vmovups \vec\()3, [rcx+rax+1536]
    vaddps \vec\()0, \vec\()0, [rdx+rax]
    vaddps \vec\()1, \vec\()1, [rdx+rax+512]
    vaddps \vec\()2, \vec\()2, [rdx+rax+1024]
    vmulps \vec\()0, \vec\()0, [r9+rax]
    vmovups [r8+rax], \vec\()0
    vmovups [rdx+rax], \vec\()1
    vmovups [rdx+rax+512], \vec\()2
    vmovups [rdx+rax+1024], \vec\()3
    add eax, \bytes
    cmp eax, 512
    jne .Lvox\@
    vzeroupper
    ret
.endm
SYNTHESIS avx2, ymm, 32
SYNTHESIS avx512, zmm, 64

// Both widths preserve the same sixteen accumulation lanes and the same
// reduction tree as the original four XMM accumulators, including for tails.
.macro FIR_PART vec, delta
    vmovups \vec\()2, [rcx+\delta]
    vmulps \vec\()2, \vec\()2, [r8+\delta]
.ifc \vec,ymm
    vmovups ymm3, [rcx+\delta+32]
    vmulps ymm3, ymm3, [r8+\delta+32]
    vaddps ymm1, ymm1, ymm3
.endif
    vaddps \vec\()0, \vec\()0, \vec\()2
.endm

.macro FIR_DOT vec, length
    vxorps xmm0, xmm0, xmm0
.ifc \vec,ymm
    vxorps xmm1, xmm1, xmm1
.endif
    FIR_PART \vec, 0
    FIR_PART \vec, 64
.if \length == 96
    FIR_PART \vec, 128
    FIR_PART \vec, 192
    FIR_PART \vec, 256
    FIR_PART \vec, 320
.endif
    REDUCE_WIDE \vec
.endm

.macro REDUCE_WIDE vec
.ifc \vec,zmm
    vextractf64x4 ymm1, zmm0, 1
.endif
    vextractf128 xmm2, ymm0, 1
    vextractf128 xmm3, ymm1, 1
    vaddps xmm0, xmm0, xmm2
    vaddps xmm1, xmm1, xmm3
    vaddps xmm0, xmm0, xmm1
    vmovhlps xmm1, xmm0, xmm0
    vaddps xmm0, xmm0, xmm1
    vpermilps xmm1, xmm0, 0x55
    vaddss xmm0, xmm0, xmm1
.endm

.macro DOWNSAMPLE suffix, vec
ENTRY sm_down3_\suffix
    test r9d, r9d
    jle .Ldown_end\@
    add rcx, 8
.Ldown\@:
    FIR_DOT \vec, 96
    vmovss [rdx], xmm0
    add rdx, 4
    add rcx, 12
    dec r9d
    jne .Ldown\@
.Ldown_end\@:
    vzeroupper
    ret
.endm
DOWNSAMPLE avx2, ymm
DOWNSAMPLE avx512, zmm

ENTRY sm_up3_avx2
    test r9d, r9d
    jle .Lup2_end
.Lup2:
    mov r10d, 3
.Lphase2:
    FIR_DOT ymm, 32
    vmovss [rdx], xmm0
    add rdx, 4
    add r8, 128
    dec r10d
    jne .Lphase2
    sub r8, 384
    add rcx, 4
    dec r9d
    jne .Lup2
.Lup2_end:
    vzeroupper
    ret

// Process all three phases of a 32-tap interpolator from one input window.
// ZMM16..31 are volatile on Win64. Reuse six coefficient vectors throughout
// the block. Group four partial sums per phase in each 128-bit quarter.
.macro PHASE_SUM out, lo, hi
    vmulps \out, zmm4, \lo
    vmulps zmm3, zmm5, \hi
    vaddps \out, \out, zmm23
    vaddps \out, \out, zmm3
.endm
.macro PAIR_SUM out, a, b
    vshuff32x4 zmm3, \a, \b, 0x88
    vshuff32x4 zmm4, \a, \b, 0xdd
    vaddps \out, zmm3, zmm4
.endm
ENTRY sm_up3_avx512
    test r9d, r9d
    jle .Lup5_end
    vmovups zmm16, [r8]
    vmovups zmm17, [r8+64]
    vmovups zmm18, [r8+128]
    vmovups zmm19, [r8+192]
    vmovups zmm20, [r8+256]
    vmovups zmm21, [r8+320]
    vmovdqu32 zmm22, [rip+.Levens]
    vpslld zmm22, zmm22, 1
    vpxord zmm23, zmm23, zmm23
.Lup5:
    vmovups zmm4, [rcx]
    vmovups zmm5, [rcx+64]
    PHASE_SUM zmm0, zmm16, zmm17
    PHASE_SUM zmm1, zmm18, zmm19
    PHASE_SUM zmm2, zmm20, zmm21
    PAIR_SUM zmm0, zmm0, zmm1
    PAIR_SUM zmm1, zmm2, zmm2
    PAIR_SUM zmm0, zmm0, zmm1
    vpermilpd zmm1, zmm0, 0x55
    vaddps zmm0, zmm0, zmm1
    vpermilps zmm1, zmm0, 0xb1
    vaddps zmm0, zmm0, zmm1
    // Take lanes 0, 4 and 8. Write exactly three floats, including on the last hop.
    vpermd zmm0, zmm22, zmm0
    vmovq [rdx], xmm0
    vextractps [rdx+8], xmm0, 2
    add rdx, 12
    add rcx, 4
    dec r9d
    jne .Lup5
.Lup5_end:
    vzeroupper
    ret

// Count must be divisible by the active width. The C# wrapper routes smaller
// multiples of four to SSE2. Normal 480/1920/3840 sample blocks always fit.
.macro MIX_WIDE suffix, vec, lanes
ENTRY sm_mix_\suffix
    vbroadcastss \vec\()2, [r8]
    vbroadcastss \vec\()3, [r8+4]
    vbroadcastss \vec\()4, [r8+8]
    vxorps xmm5, xmm5, xmm5
    vsubps \vec\()5, \vec\()5, \vec\()4
    vxorps xmm0, xmm0, xmm0
    test r9d, r9d
    jle .Lmix_end\@
.Lmix\@:
    vmulps \vec\()1, \vec\()2, [rcx]
    vmulps \vec\()2, \vec\()3, [rdx]
    vaddps \vec\()1, \vec\()1, \vec\()2
.ifc \vec,ymm
    vcmpps ymm2, ymm1, ymm1, 7
    vandps ymm1, ymm1, ymm2
.else
    vcmpps k1, zmm1, zmm1, 7
    vmovaps zmm1{k1}{z}, zmm1
.endif
    vmaxps \vec\()1, \vec\()1, \vec\()5
    vminps \vec\()1, \vec\()1, \vec\()4
    vmovups [rcx], \vec\()1
    vmaxps \vec\()0, \vec\()0, \vec\()1
    vxorps xmm2, xmm2, xmm2
    vsubps \vec\()2, \vec\()2, \vec\()1
    vmaxps \vec\()0, \vec\()0, \vec\()2
    vbroadcastss \vec\()2, [r8]
    add rcx, 4*\lanes
    add rdx, 4*\lanes
    sub r9d, \lanes
    jg .Lmix\@
.ifc \vec,zmm
    vextractf64x4 ymm1, zmm0, 1
    vmaxps ymm0, ymm0, ymm1
.endif
    vextractf128 xmm1, ymm0, 1
    vmaxps xmm0, xmm0, xmm1
    vmovhlps xmm1, xmm0, xmm0
    vmaxps xmm0, xmm0, xmm1
    vpermilps xmm1, xmm0, 0x55
    vmaxss xmm0, xmm0, xmm1
.Lmix_end\@:
    vzeroupper
    ret
.endm
MIX_WIDE avx2, ymm, 8
MIX_WIDE avx512, zmm, 16
