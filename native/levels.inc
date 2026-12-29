// Post-filter level control. Use a fixed 10 ms quantum in both models.
// Energy is the sum of squares, reduced in the same order on every ISA.
// The caller supplies finite samples, a linear ramp table and two gains
// [start, end - start]. Gain endpoints already include peak limiting.

ENTRY sm_energy480
    xor eax, eax
    xorps xmm0, xmm0
    xorps xmm1, xmm1
    xorps xmm2, xmm2
    xorps xmm3, xmm3
.Lenergy:
    .irp i,0,1,2,3
        movups xmm4, [rcx+rax+16*\i]
        mulps xmm4, xmm4
        addps xmm\i, xmm4
    .endr
    add eax, 64
    cmp eax, 1920
    jne .Lenergy
    REDUCE_SSE
    ret

ENTRY sm_ramp480
    movss xmm2, [r8]
    shufps xmm2, xmm2, 0
    movss xmm3, [r8+4]
    shufps xmm3, xmm3, 0
    xorps xmm0, xmm0
    xor eax, eax
.Lramp:
    movups xmm1, [rdx+rax]
    mulps xmm1, xmm3
    addps xmm1, xmm2
    movups xmm4, [rcx+rax]
    mulps xmm1, xmm4
    movups [rcx+rax], xmm1
    maxps xmm0, xmm1
    xorps xmm4, xmm4
    subps xmm4, xmm1
    maxps xmm0, xmm4
    add eax, 16
    cmp eax, 1920
    jne .Lramp
    movhlps xmm1, xmm0
    maxps xmm0, xmm1
    movaps xmm1, xmm0
    shufps xmm1, xmm1, 0x55
    maxss xmm0, xmm1
    ret

.macro LEVELS suffix, vec, bytes
ENTRY sm_energy480_\suffix
    xor eax, eax
    vxorps xmm0, xmm0, xmm0
    vxorps xmm1, xmm1, xmm1
.Lenergy\@:
    vmovups \vec\()2, [rcx+rax]
    vmulps \vec\()2, \vec\()2, \vec\()2
    vaddps \vec\()0, \vec\()0, \vec\()2
.ifc \vec,ymm
    vmovups ymm3, [rcx+rax+32]
    vmulps ymm3, ymm3, ymm3
    vaddps ymm1, ymm1, ymm3
.endif
    add eax, 64
    cmp eax, 1920
    jne .Lenergy\@
    REDUCE_WIDE \vec
    vzeroupper
    ret

ENTRY sm_ramp480_\suffix
    vbroadcastss \vec\()2, [r8]
    vbroadcastss \vec\()3, [r8+4]
    vxorps xmm0, xmm0, xmm0
    vxorps xmm4, xmm4, xmm4
    xor eax, eax
.Lramp\@:
    vmulps \vec\()1, \vec\()3, [rdx+rax]
    vaddps \vec\()1, \vec\()1, \vec\()2
    vmulps \vec\()1, \vec\()1, [rcx+rax]
    vmovups [rcx+rax], \vec\()1
    vmaxps \vec\()0, \vec\()0, \vec\()1
    vsubps \vec\()1, \vec\()4, \vec\()1
    vmaxps \vec\()0, \vec\()0, \vec\()1
    add eax, \bytes
    cmp eax, 1920
    jne .Lramp\@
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
    vzeroupper
    ret
.endm

LEVELS avx2, ymm, 32
LEVELS avx512, zmm, 64
