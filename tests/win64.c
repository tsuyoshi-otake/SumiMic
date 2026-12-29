// Linux x86-64 test shim. Enter the Windows build of each leaf using the
// Microsoft x64 calling convention. No shim is shipped with the app.
#define W __attribute__((ms_abi))
#define WRAP4(fn, ret, t2, t3, t4) \
  extern W ret w_##fn(float*, t2, t3, t4); \
  ret fn(float *a, t2 b, t3 c, t4 d) { return w_##fn(a,b,c,d); }
WRAP4(sm_pack, void, float*, int*, float*)
WRAP4(sm_dpdf_ola, void, float*, float*, float*)
WRAP4(sm_vox_ola, void, float*, float*, float*)
WRAP4(sm_down3, void, float*, float*, int)
WRAP4(sm_up3, void, float*, float*, int)
WRAP4(sm_mix, float, float*, float*, int)
extern W void w_sm_mirror(float*, int*, float*);
void sm_mirror(float *a, int *b, float *c) { w_sm_mirror(a,b,c); }
extern W void w_sm_fft960(float*, float*, float*);
void sm_fft960(float *a, float *b, float *c) { w_sm_fft960(a,b,c); }
#define WRAP_WIDE(suffix) \
  WRAP4(sm_dpdf_ola_##suffix, void, float*, float*, float*) \
  WRAP4(sm_vox_ola_##suffix, void, float*, float*, float*) \
  WRAP4(sm_down3_##suffix, void, float*, float*, int) \
  WRAP4(sm_up3_##suffix, void, float*, float*, int) \
  WRAP4(sm_mix_##suffix, float, float*, float*, int) \
  extern W void w_sm_fft960_##suffix(float*, float*, float*); \
  void sm_fft960_##suffix(float *a, float *b, float *c) { w_sm_fft960_##suffix(a,b,c); }
WRAP_WIDE(avx2)
WRAP_WIDE(avx512)
#define LEVELS(suffix) \
  extern W float w_sm_energy480##suffix(float*); \
  float sm_energy480##suffix(float *a) { return w_sm_energy480##suffix(a); } \
  extern W float w_sm_ramp480##suffix(float*,float*,float*); \
  float sm_ramp480##suffix(float *a,float *b,float *c) { return w_sm_ramp480##suffix(a,b,c); }
LEVELS()
LEVELS(_avx2)
LEVELS(_avx512)
#define PLAYOUT(suffix) \
  extern W void w_sm_stereo##suffix(float*, float*, int); \
  void sm_stereo##suffix(float *a, float *b, int n) { w_sm_stereo##suffix(a,b,n); } \
  extern W void w_sm_scores##suffix(float*, float*); \
  void sm_scores##suffix(float *a, float *b) { w_sm_scores##suffix(a,b); }
PLAYOUT()
PLAYOUT(_avx2)
PLAYOUT(_avx512)
