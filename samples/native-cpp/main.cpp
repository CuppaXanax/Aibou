#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include "aibou_abi.h"

// Minimal idiomatic C++20 RAII ComPtr for Aibou COM-inspired interfaces
template <typename T>
class AibouPtr {
public:
    AibouPtr() = default;
    explicit AibouPtr(T* ptr) : ptr_(ptr) {}
    ~AibouPtr() { reset(); }

    AibouPtr(const AibouPtr& other) : ptr_(other.ptr_) {
        if (ptr_) ptr_->vtbl->AddRef(ptr_);
    }
    AibouPtr& operator=(const AibouPtr& other) {
        if (this != &other) {
            reset();
            ptr_ = other.ptr_;
            if (ptr_) ptr_->vtbl->AddRef(ptr_);
        }
        return *this;
    }

    void reset() {
        if (ptr_) {
            ptr_->vtbl->Release(ptr_);
            ptr_ = nullptr;
        }
    }

    T* get() const { return ptr_; }
    T** put() { reset(); return &ptr_; }
    explicit operator bool() const { return ptr_ != nullptr; }

private:
    T* ptr_ = nullptr;
};

using CreateEngineFn = AibouResult(__stdcall*)(const AibouEngineConfig*, IAibouEngine**);

int main(int argc, char** argv) {
    const char* dllPath = argc > 1
        ? argv[1]
        : "D:\\gamedev\\aibou\\src\\Aibou.Interop.Native\\bin\\arm64\\Release\\net10.0\\win-arm64\\publish\\Aibou.Interop.Native.dll";

    std::printf("=== Aibou C++20 Native Consumer (COM-Inspired Native AOT ABI) ===\n");
    HMODULE mod = LoadLibraryA(dllPath);
    if (!mod) {
        std::fprintf(stderr, "Failed to load DLL: %s\n", dllPath);
        return 1;
    }

    auto createEngine = reinterpret_cast<CreateEngineFn>(GetProcAddress(mod, "aibou_create_engine"));
    if (!createEngine) {
        std::fprintf(stderr, "Symbol aibou_create_engine not found\n");
        return 1;
    }

    AibouEngineConfig cfg{ 640, 360, AIBOU_ADAPTER_DEFAULT, 1 };
    AibouPtr<IAibouEngine> engine;
    if (createEngine(&cfg, engine.put()) != AIBOU_OK || !engine) {
        std::fprintf(stderr, "aibou_create_engine failed\n");
        return 1;
    }

    // Verify QueryInterface versioning
    IAibouUnknown* unk = nullptr;
    if (engine.get()->vtbl->QueryInterface(engine.get(), &IID_IAibouUnknown, reinterpret_cast<void**>(&unk)) != AIBOU_OK) {
        std::fprintf(stderr, "QueryInterface(IAibouUnknown) failed\n");
        return 1;
    }
    unk->vtbl->Release(unk);

    AibouCapabilities caps{};
    engine.get()->vtbl->GetCapabilities(engine.get(), &caps);
    std::printf("Capabilities : SM %d.%d, Bindless=%d, RT=%d, MeshShader=%d, SW=%d\n",
        caps.shader_model_major, caps.shader_model_minor, caps.bindless_tier,
        caps.ray_tracing_tier, caps.mesh_shader_tier, caps.is_software_adapter);

    uint32_t pbrModel = 0, vrmModel = 0, pbrInst = 0, vrmInst = 0;
    engine.get()->vtbl->LoadBuiltinSampleModel(engine.get(), 0, &pbrModel);
    engine.get()->vtbl->LoadBuiltinSampleModel(engine.get(), 1, &vrmModel);
    engine.get()->vtbl->SpawnModelInstance(engine.get(), pbrModel, -1.2f, 0.2f, 0.0f, &pbrInst);
    engine.get()->vtbl->SpawnModelInstance(engine.get(), vrmModel,  1.0f, 0.1f, 0.4f, &vrmInst);
    engine.get()->vtbl->SetCamera(engine.get(), 0.0f, 1.2f, 3.8f, 0.0f, 0.2f, 0.0f);

    for (int f = 0; f < 60; ++f) {
        engine.get()->vtbl->UpdateInstancePosition(engine.get(), pbrInst, -1.2f, 0.2f, 0.0f, f * 0.05f);
        engine.get()->vtbl->Tick(engine.get(), 1.0 / 60.0);
    }

    AibouFrameStats stats{};
    engine.get()->vtbl->GetFrameStats(engine.get(), &stats);
    std::printf("Frame Stats  : frames=%llu, cpu=%.3f ms, gpu=%.3f ms, draws=%d, passes=%d, instances=%d\n",
        static_cast<unsigned long long>(stats.frame_index),
        stats.last_cpu_frame_ms, stats.last_gpu_frame_ms,
        stats.draw_calls, stats.render_graph_passes, stats.active_instances);

    constexpr int iters = 100000;
    auto t0 = std::chrono::steady_clock::now();
    for (int i = 0; i < iters; ++i) {
        engine.get()->vtbl->GetFrameStats(engine.get(), &stats);
    }
    auto t1 = std::chrono::steady_clock::now();
    double nsPerCall = std::chrono::duration<double, std::nano>(t1 - t0).count() / iters;
    std::printf("ABI Dispatch : %.1f ns/call (%d GetFrameStats calls across C++20 -> Native AOT vtable)\n", nsPerCall, iters);

    return 0;
}
