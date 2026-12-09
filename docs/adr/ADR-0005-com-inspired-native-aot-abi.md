# ADR-0005: Cross-Platform COM-Inspired Native AOT ABI

## Status
Archived (Validated at commit `c8219fb`, removed from active tree to eliminate ABI maintenance tax during early engine & platform bringup; `<IsAotCompatible>true</IsAotCompatible>` is retained across all engine assemblies.)

## Context
Aibou's vision includes language-neutral consumption: native C++ and Rust applications must be able to embed and drive the **exact same engine implementation** via a stable binary ABI without a separate native rewrite, runtime CLR hosting boilerplate, or fragile C++ ABI coupling.

## Decision

### 1. Single Implementation via .NET Native AOT
- `Aibou.Interop.Native` references the exact same managed engine assemblies (`Aibou.Core`, `Aibou.Rhi`, `Aibou.Rhi.D3D12`, `Aibou.Rendering`, `Aibou.Content`, `Aibou.Animation`) and compiles with `<PublishAot>true</PublishAot>` into a standalone native shared library (`Aibou.Native.dll` / `.so` / `.dylib`).
- Entry points and interface methods are exported via `[UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]` and static function pointer tables (`delegate* unmanaged[Stdcall]<...>`).

### 2. COM-Inspired Binary Contract (`aibou_abi.h`)
- **Uniform error handling:** Every ABI call returns `AibouResult` (`int32_t`, `0` = `AIBOU_OK`, negative = error codes). Managed exceptions never cross the ABI boundary; they are caught and mapped to `AibouResult` + thread-local error message (`aibou_get_last_error`).
- **Interface identity & versioning:** Every interface has a 128-bit `AibouGuid`. Base interface `IAibouUnknown` provides:
  - `QueryInterface(self, guid*, out void**)`
  - `AddRef(self)` -> `uint32_t`
  - `Release(self)` -> `uint32_t`
- **Explicit vtable layout:** Each native object is an unmanaged struct whose first field is a pointer to an immutable static vtable (`IAibouEngineVtbl*`, `IAibouContentVtbl*`, `IAibouSceneVtbl*`, etc.), followed by an atomic `RefCount` and a `GCHandle` pointing to the underlying managed Aibou object.
- **No hidden allocations across the boundary:** Callers pass fixed-size structs (`AibouCameraDesc`, `AibouTransform`, `AibouFrameStats`, `AibouViewportDesc`) by pointer; string inputs use UTF-8 `(const char* ptr, uint32_t len)` slices.

### 3. Idiomatic Language Projections
- **Rust (`samples/native-rust`):** Safe RAII wrapper types (`AibouEngine`, `AibouScene`) implementing `Drop` (calling `Release`), `Clone` (calling `AddRef`), and returning `Result<T, AibouError>`.
- **C++20 (`samples/native-cpp`):** Header-only `aibou::ComPtr<T>` wrapper with RAII ref-counting and `std::expected` / status helpers.

## Consequences
- **Positive:** Zero CLR host bootstrapping for native apps; clean ABI versioning via `QueryInterface`; identical runtime behavior between C#, Rust, and C++ consumers; predictable call overhead (single indirect function pointer call + GCHandle dereference, ~10–30 ns).
- **Negative:** Native AOT requires trimming-safe code (no runtime `Reflection.Emit` or unbounded dynamic DI scanning); ABI structs must remain blittable (`unmanaged`).
