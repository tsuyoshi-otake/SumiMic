// Render helpers. n is a positive multiple of the selected lane count.
// mono[n] -> interleaved pairs[2*n]. Duplicate bits, including signed zero.
ENTRY sm_stereo
    xor eax, eax
.Lstereo:
    movups xmm0, [rcx+rax*4]
    movaps xmm1, xmm0
    unpcklps xmm0, xmm0
    unpckhps xmm1, xmm1
    movups [rdx+rax*8], xmm0
    movups [rdx+rax*8+16], xmm1
    add eax, 4
    cmp eax, r8d
    jb .Lstereo
    ret

.macro STEREO suffix, vec, bytes
ENTRY sm_stereo_\suffix
    xor eax, eax
.Lstereo\@:
    vpmovzxdq \vec\()0, [rcx+rax*4]
    vpmovzxdq \vec\()1, [rcx+rax*4+\bytes/2]
    vpshufd \vec\()0, \vec\()0, 0xa0
    vpshufd \vec\()1, \vec\()1, 0xa0
    vmovups [rdx+rax*8], \vec\()0
    vmovups [rdx+rax*8+\bytes], \vec\()1
    add eax, \bytes/4
    cmp eax, r8d
    jb .Lstereo\@
    vzeroupper
    ret
.endm

STEREO avx2, ymm, 32
STEREO avx512, zmm, 64

// (mono[720], error[432]). Each lane scores one candidate lag 144..575
// over the first 144 samples. Preserve scalar summation order across ISAs.
// The strides and vector widths below all divide 432 samples exactly.
.macro SCORES symbol, vec, bytes
ENTRY \symbol
    xor r8d, r8d
.Llags\@:
    lea r9, [rcx+r8+576]
    xor eax, eax
.ifc \vec,xmm
    xorps xmm0, xmm0
.else
    vxorps xmm0, xmm0, xmm0
.endif
.Lwindow\@:
.ifc \vec,xmm
    movss xmm1, [rcx+rax]
    shufps xmm1, xmm1, 0
    movups xmm2, [r9+rax]
    subps xmm1, xmm2
    mulps xmm1, xmm1
    addps xmm0, xmm1
.else
    vbroadcastss \vec\()1, [rcx+rax]
    vsubps \vec\()1, \vec\()1, [r9+rax]
    vmulps \vec\()1, \vec\()1, \vec\()1
    vaddps \vec\()0, \vec\()0, \vec\()1
.endif
    add eax, 4
    cmp eax, 576
    jb .Lwindow\@
.ifc \vec,xmm
    movups [rdx+r8], xmm0
.else
    vmovups [rdx+r8], \vec\()0
.endif
    add r8d, \bytes
    cmp r8d, 1728
    jb .Llags\@
.ifnc \vec,xmm
    vzeroupper
.endif
    ret
.endm

SCORES sm_scores, xmm, 16
SCORES sm_scores_avx2, ymm, 32
SCORES sm_scores_avx512, zmm, 64
