// DirectML ships its own version of ORT. No OrtValue, allocators or other
// objects from the CPU runtime cross this boundary, only pinned float buffers.
#include <onnxruntime_c_api.h>

#ifdef _WIN32
#define EXPORT __declspec(dllexport)
#else
#define EXPORT
#endif

typedef OrtStatus* (ORT_API_CALL *AppendDml)(OrtSessionOptions*, int);

typedef struct {
    const OrtApi *api;
    OrtEnv *env;
    OrtSession *session;
    OrtMemoryInfo *memory;
} Device;

static int ok(const OrtApi *api, OrtStatus *status) {
    if (!status) return 1;
    api->ReleaseStatus(status);
    return 0;
}

static int equal(const char *a, const char *b) {
    while (*a && *a == *b) { ++a; ++b; }
    return *a == *b;
}

// A successful session alone is insufficient: ORT can put all nodes on CPU.
static int accelerated(const Device *d) {
    const OrtApi *a = d->api;
    const OrtEpAssignedSubgraph *const *groups;
    size_t count;
    if (!ok(a, a->Session_GetEpGraphAssignmentInfo(d->session, &groups, &count))) return 0;
    for (size_t i = 0; i < count; ++i) {
        const char *provider;
        if (!ok(a, a->EpAssignedSubgraph_GetEpName(groups[i], &provider)) ||
            !equal(provider, "DmlExecutionProvider")) continue;
        const OrtEpAssignedNode *const *nodes;
        size_t n;
        if (!ok(a, a->EpAssignedSubgraph_GetNodes(groups[i], &nodes, &n))) return 0;
        for (size_t j = 0; j < n; ++j) {
            const char *op;
            if (!ok(a, a->EpAssignedNode_GetOperatorType(nodes[j], &op))) return 0;
            if (equal(op, "LSTM") || equal(op, "MatMul") || equal(op, "Conv") || equal(op, "Gemm")) return 1;
        }
    }
    return 0;
}

EXPORT size_t sg_size(void) { return sizeof(Device); }

// The caller zero-initializes the device and calls sg_close even on error.
// Version the export so an older bridge cannot silently use device zero.
EXPORT int sg_open_device(Device *d, const OrtApiBase *base, AppendDml append,
                          const ORTCHAR_T *path, int adapter) {
    if (adapter < 0) return 0;
    const OrtApi *a = d->api = base->GetApi(ORT_API_VERSION);
    OrtSessionOptions *opts = NULL;
    if (!a || !append || !ok(a, a->CreateEnv(ORT_LOGGING_LEVEL_ERROR, "SumiMic", &d->env)) ||
        !ok(a, a->CreateSessionOptions(&opts))) return 0;
    int success = ok(a, a->SetIntraOpNumThreads(opts, 1)) &&
        ok(a, a->SetInterOpNumThreads(opts, 1)) &&
        ok(a, a->DisableMemPattern(opts)) &&
        ok(a, a->SetSessionExecutionMode(opts, ORT_SEQUENTIAL)) &&
        ok(a, a->AddSessionConfigEntry(opts, "session.record_ep_graph_assignment_info", "1")) &&
        ok(a, append(opts, adapter)) &&
        ok(a, a->CreateSession(d->env, path, opts, &d->session)) &&
        accelerated(d) &&
        ok(a, a->CreateCpuMemoryInfo(OrtArenaAllocator, OrtMemTypeDefault, &d->memory));
    a->ReleaseSessionOptions(opts);
    return success;
}

EXPORT void sg_close(Device *d) {
    if (d->memory) d->api->ReleaseMemoryInfo(d->memory);
    if (d->session) d->api->ReleaseSession(d->session);
    if (d->env) d->api->ReleaseEnv(d->env);
}

EXPORT int sg_tensor(Device *d, float *data, size_t bytes, const int64_t *shape, size_t rank, OrtValue **value) {
    return ok(d->api, d->api->CreateTensorWithDataAsOrtValue(
        d->memory, data, bytes, shape, rank, ONNX_TENSOR_ELEMENT_DATA_TYPE_FLOAT, value));
}

EXPORT void sg_release(Device *d, OrtValue *value) {
    d->api->ReleaseValue(value);
}

// Bind the two supported streaming signatures. Inputs precede outputs;
// state is always double-buffered, including when a GPU run has to be retried.
EXPORT int sg_run_bound(Device *d, OrtValue **values, int count) {
    if (count == 4) {
        static const char *const inputs[] = {"spec", "state_in"};
        static const char *const outputs[] = {"spec_e", "state_out"};
        return ok(d->api, d->api->Run(d->session, NULL, inputs, (const OrtValue *const *)values, 2,
                                      outputs, 2, values + 2));
    }
    if (count != 9) return 0;
    static const char *const inputs[] = {"wav", "enroll_n", "k", "v", "h", "c"};
    static const char *const outputs[] = {"frames", "h_out", "c_out"};
    return ok(d->api, d->api->Run(d->session, NULL, inputs, (const OrtValue *const *)values, 6,
                                  outputs, 3, values + 6));
}
