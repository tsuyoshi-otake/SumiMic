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
