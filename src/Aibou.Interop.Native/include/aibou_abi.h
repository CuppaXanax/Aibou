#ifndef AIBOU_ABI_H
#define AIBOU_ABI_H

#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

typedef int32_t AibouResult;

#define AIBOU_OK              ((AibouResult)0)
#define AIBOU_E_INVALID_ARG   ((AibouResult)-1)
#define AIBOU_E_NO_INTERFACE  ((AibouResult)-2)
#define AIBOU_E_INTERNAL      ((AibouResult)-3)
#define AIBOU_E_NOT_FOUND     ((AibouResult)-4)

typedef struct AibouGuid {
    uint32_t data1;
    uint16_t data2;
    uint16_t data3;
    uint8_t  data4[8];
} AibouGuid;

/* {00000001-A1B0-4000-8000-000000000001} */
static const AibouGuid IID_IAibouUnknown = {
    0x00000001u, 0xA1B0u, 0x4000u, { 0x80, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01 }
};

/* {00000002-A1B0-4000-8000-000000000001} */
static const AibouGuid IID_IAibouEngine = {
    0x00000002u, 0xA1B0u, 0x4000u, { 0x80, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01 }
};

#define AIBOU_ADAPTER_DEFAULT          0u
#define AIBOU_ADAPTER_HIGH_PERFORMANCE 1u
#define AIBOU_ADAPTER_SOFTWARE         2u

typedef struct AibouEngineConfig {
    uint32_t width;
    uint32_t height;
    uint32_t adapter_preference;
    uint32_t enable_temporal_jitter;
} AibouEngineConfig;

typedef struct AibouCapabilities {
    uint64_t dedicated_vram_bytes;
    int32_t  shader_model_major;
    int32_t  shader_model_minor;
    int32_t  bindless_tier;
    int32_t  mesh_shader_tier;
    int32_t  ray_tracing_tier;
    int32_t  is_software_adapter;
} AibouCapabilities;

typedef struct AibouFrameStats {
    uint64_t frame_index;
    double   last_cpu_frame_ms;
    double   last_gpu_frame_ms;
    int32_t  draw_calls;
    int32_t  render_graph_passes;
    int32_t  active_instances;
} AibouFrameStats;

typedef struct IAibouUnknown IAibouUnknown;
typedef struct IAibouEngine  IAibouEngine;

typedef struct IAibouUnknownVtbl {
    AibouResult (*QueryInterface)(IAibouUnknown* self, const AibouGuid* iid, void** out_obj);
    uint32_t    (*AddRef)(IAibouUnknown* self);
    uint32_t    (*Release)(IAibouUnknown* self);
} IAibouUnknownVtbl;

struct IAibouUnknown {
    const IAibouUnknownVtbl* vtbl;
};

typedef struct IAibouEngineVtbl {
    /* IAibouUnknown base */
    AibouResult (*QueryInterface)(IAibouEngine* self, const AibouGuid* iid, void** out_obj);
    uint32_t    (*AddRef)(IAibouEngine* self);
    uint32_t    (*Release)(IAibouEngine* self);

    /* IAibouEngine methods */
    AibouResult (*GetCapabilities)(IAibouEngine* self, AibouCapabilities* out_caps);
    AibouResult (*LoadBuiltinSampleModel)(IAibouEngine* self, uint32_t sample_kind, uint32_t* out_model_id);
    AibouResult (*SpawnModelInstance)(IAibouEngine* self, uint32_t model_id, float x, float y, float z, uint32_t* out_instance_id);
    AibouResult (*UpdateInstancePosition)(IAibouEngine* self, uint32_t instance_id, float x, float y, float z, float rot_y_rad);
    AibouResult (*SetCamera)(IAibouEngine* self, float px, float py, float pz, float tx, float ty, float tz);
    AibouResult (*Tick)(IAibouEngine* self, double delta_time_seconds);
    AibouResult (*GetFrameStats)(IAibouEngine* self, AibouFrameStats* out_stats);
} IAibouEngineVtbl;

struct IAibouEngine {
    const IAibouEngineVtbl* vtbl;
};

/* Exported factory entry point from Aibou.Interop.Native */
AibouResult aibou_create_engine(const AibouEngineConfig* config, IAibouEngine** out_engine);

#ifdef __cplusplus
}
#endif

#endif /* AIBOU_ABI_H */
