// SumiMic signal path. Intel syntax, x86-64 SSE2 / AVX2 / AVX-512F, no CRT, heap or global state.
// Leaf functions use only Win64 volatile registers. ELF tests enter through
// a register shuffle. Pointers may be unaligned. The caller owns all buffers.
.intel_syntax noprefix
.text
.macro ENTRY symbol
    .p2align 4
    .globl \symbol
\symbol:
#ifndef _WIN32
    mov r9, rcx
    mov r8, rdx
    mov rcx, rdi
    mov rdx, rsi
#endif
.endm

// (real[960], window[960], permutation[960], complex[960])
ENTRY sm_pack
    xor eax, eax
    pxor xmm0, xmm0
.Lpack:
    mov r10d, [r8+rax*4]
    movss xmm0, [rcx+r10*4]
    mulss xmm0, [rdx+r10*4]
    movq [r9+rax*8], xmm0
    inc eax
    cmp eax, 960
    jne .Lpack
    ret

// (complex[481], permutation[960], complex[960])
// Conjugate the Hermitian spectrum for a real inverse with the forward FFT.
ENTRY sm_mirror
    xor eax, eax
.Lmirror:
    mov r10d, [rdx+rax*4]
    cmp r10d, 480
    ja .Lreflected
    mov r11, [rcx+r10*8]
    btc r11, 63
    jmp .Lmirror_store
.Lreflected:
    neg r10d
    add r10d, 960
    mov r11, [rcx+r10*8]
.Lmirror_store:
    mov [r8+rax*8], r11
    inc eax
    cmp eax, 960
    jne .Lmirror
    ret

// Mixed-radix DIT FFT. The plan packs 2, 4 or 8 complex values per vector.
// Each leg stores a vector of duplicated cosines followed by signed sines.
// Multiplication and addition stay separate to match SSE2 rounding.
.macro LEG offset, vec, bytes
.ifc \vec,legacy
    movups xmm1, [rcx+r11+\offset]
    movaps xmm2, xmm1
    shufps xmm2, xmm2, 0xb1
    movups xmm3, [r10]
    movups xmm4, [r10+16]
    mulps xmm1, xmm3
    mulps xmm2, xmm4
    addps xmm1, xmm2
    addps xmm0, xmm1
.else
    vmovups \vec\()1, [rcx+r11+\offset]
    vpermilps \vec\()2, \vec\()1, 0xb1
    vmulps \vec\()1, \vec\()1, [r10]
    vmulps \vec\()2, \vec\()2, [r10+\bytes]
    vaddps \vec\()1, \vec\()1, \vec\()2
    vaddps \vec\()0, \vec\()0, \vec\()1
.endif
    add r10, 2*\bytes
.endm

.macro STAGE step, radix, vec=legacy, bytes=16
    mov eax, 7680
.Lgroup\@:
    mov r10, r8
    xor r9d, r9d
    xor r11d, r11d
.Lpair\@:
.ifc \vec,legacy
    movups xmm0, [rcx+r11]
.else
    vmovups \vec\()0, [rcx+r11]
.endif
    LEG (8*\step), \vec, \bytes
    .if \radix >= 3
        LEG (16*\step), \vec, \bytes
    .endif
    .if \radix == 5
        LEG (24*\step), \vec, \bytes
        LEG (32*\step), \vec, \bytes
    .endif
.ifc \vec,legacy
    movups [rdx+r9], xmm0
.else
    vmovups [rdx+r9], \vec\()0
.endif
    add r11d, \bytes
    cmp r11d, (8*\step)
    jne .Lnext\@
    xor r11d, r11d
.Lnext\@:
    add r9d, \bytes
    cmp r9d, (8*\step*\radix)
    jne .Lpair\@
    add rcx, (8*\step*\radix)
    add rdx, (8*\step*\radix)
    sub eax, (8*\step*\radix)
    jne .Lgroup\@
    sub rcx, 7680
    sub rdx, 7680
    xchg rcx, rdx
    mov r8, r10
.endm

// (complex[960] in digit-reversed order, scratch[960] complex, twiddles)
// Eight stages exchange the two pointers. Natural-order output in the first.
ENTRY sm_fft960
    xor eax, eax
.Lfirst:
    movups xmm0, [rcx+rax]
    movaps xmm1, xmm0
    movaps xmm2, xmm0
    movhlps xmm1, xmm1
    addps xmm0, xmm1
    subps xmm2, xmm1
    movlhps xmm0, xmm2
    movups [rdx+rax], xmm0
    add eax, 16
    cmp eax, 7680
    jne .Lfirst
    xchg rcx, rdx
    STAGE 2, 2
    STAGE 4, 2
    STAGE 8, 2
    STAGE 16, 2
    STAGE 32, 2
    STAGE 64, 3
    STAGE 192, 5
    ret

// (complex[960], scaledWindow[960], overlap[480], out[480])
ENTRY sm_dpdf_ola
    xor eax, eax
.Lola:
    movups xmm0, [rcx+rax*2]
    movups xmm1, [rcx+rax*2+16]
    shufps xmm0, xmm1, 0x88
    movups xmm1, [rdx+rax]
    mulps xmm0, xmm1
    movups xmm2, [r8+rax]
    addps xmm0, xmm2
    movups [r9+rax], xmm0
    movups xmm0, [rcx+rax*2+3840]
    movups xmm1, [rcx+rax*2+3856]
    shufps xmm0, xmm1, 0x88
    movups xmm1, [rdx+rax+1920]
    mulps xmm0, xmm1
    movups [r8+rax], xmm0
    add eax, 16
    cmp eax, 1920
    jne .Lola
    ret

// (frame[512], overlap[384], out[128], normalization[128])
// Commit one VoxLock hop, fold the next two and save the fourth.
ENTRY sm_vox_ola
    xor eax, eax
.Lvox:
    movups xmm0, [rcx+rax]
    movups xmm1, [rdx+rax]
    addps xmm0, xmm1
    movups xmm2, [r9+rax]
    mulps xmm0, xmm2
    movups [r8+rax], xmm0
    movups xmm0, [rcx+rax+512]
    movups xmm1, [rdx+rax+512]
    addps xmm0, xmm1
    movups [rdx+rax], xmm0
    movups xmm0, [rcx+rax+1024]
    movups xmm1, [rdx+rax+1024]
    addps xmm0, xmm1
    movups [rdx+rax+512], xmm0
    movups xmm0, [rcx+rax+1536]
    movups [rdx+rax+1024], xmm0
    add eax, 16
    cmp eax, 512
    jne .Lvox
    ret

// Dot product, 16 taps per iteration. Four independent accumulators
// break the dependency chain. Inputs have history prepended.
.macro DOT length
    xor eax, eax
    xorps xmm0, xmm0
    xorps xmm1, xmm1
    xorps xmm2, xmm2
    xorps xmm3, xmm3
.Ldot\@:
    .irp n,0,1,2,3
        movups xmm4, [rcx+rax+16*\n]
        movups xmm5, [r8+rax+16*\n]
        mulps xmm4, xmm5
        addps xmm\n, xmm4
    .endr
    add eax, 64
    cmp eax, (4*\length)
    jne .Ldot\@
    REDUCE_SSE
.endm

.macro REDUCE_SSE
    addps xmm0, xmm1
    addps xmm2, xmm3
    addps xmm0, xmm2
    movhlps xmm1, xmm0
    addps xmm0, xmm1
    movaps xmm1, xmm0
    shufps xmm1, xmm1, 0x55
    addss xmm0, xmm1
.endm

// (history[95] + in[3*n], out[n], taps[96], n)
ENTRY sm_down3
    test r9d, r9d
    jle .Ldown_end
    add rcx, 8
.Ldown:
    DOT 96
    movss [rdx], xmm0
    add rdx, 4
    add rcx, 12
    dec r9d
    jne .Ldown
.Ldown_end:
    ret

// (history[31] + in[n], out[3*n], polyphase[3][32], n)
ENTRY sm_up3
    test r9d, r9d
    jle .Lup_end
.Lup:
    mov r10d, 3
.Lphase:
    DOT 32
    movss [rdx], xmm0
    add rdx, 4
    add r8, 128
    dec r10d
    jne .Lphase
    sub r8, 384
    add rcx, 4
    dec r9d
    jne .Lup
.Lup_end:
    ret

// (wet in/out, aligned dry, [wetGain,dryGain,ceiling], n divisible by 4)
// Clip, silence NaNs and return absolute peak. VoxLock never receives dry.
ENTRY sm_mix
    movss xmm2, [r8]
    shufps xmm2, xmm2, 0
    movss xmm3, [r8+4]
    shufps xmm3, xmm3, 0
    movss xmm4, [r8+8]
    shufps xmm4, xmm4, 0
    xorps xmm5, xmm5
    subps xmm5, xmm4
    xorps xmm0, xmm0
    test r9d, r9d
    jle .Lmix_end
.Lmix:
    movups xmm1, [rcx]
    mulps xmm1, xmm2
    // Reload wet gain from the buffer at r8 to keep XMM6..15 untouched on Windows.
    movaps xmm2, xmm1
    movups xmm1, [rdx]
    mulps xmm1, xmm3
    addps xmm1, xmm2
    movaps xmm2, xmm1
    cmpordps xmm2, xmm2
    andps xmm1, xmm2
    maxps xmm1, xmm5
    minps xmm1, xmm4
    movups [rcx], xmm1
    maxps xmm0, xmm1
    xorps xmm2, xmm2
    subps xmm2, xmm1
    maxps xmm0, xmm2
    movss xmm2, [r8]
    shufps xmm2, xmm2, 0
    add rcx, 16
    add rdx, 16
    sub r9d, 4
    jg .Lmix
    movhlps xmm1, xmm0
    maxps xmm0, xmm1
    movaps xmm1, xmm0
    shufps xmm1, xmm1, 0x55
    maxss xmm0, xmm1
.Lmix_end:
    ret

#include "wide.inc"
#include "levels.inc"
#include "playout.inc"

#ifndef _WIN32
.section .note.GNU-stack,"",@progbits
#endif
