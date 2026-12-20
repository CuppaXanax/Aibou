# ADR-0003: Extensible Render Graph and Scalability Toward UE5-Class Features

## Status
Accepted

## Context
Modern AAA renderers compose dozens of passes (shadow maps, visibility/G-buffer, deferred/forward lighting, ray-traced GI/reflections, temporal AA/upscaling, post-processing) while allowing middleware and game teams to inject custom passes without modifying core engine code.

## Decision

### 1. Extensible Render Graph (`Aibou.Rendering.RenderGraph`)
- Each frame, registered `IRenderPass` instances declare their resource reads, writes, render targets, and transient allocations via `RenderGraphBuilder`.
- The graph compiles a deterministic pass execution order, synthesizes `RhiResourceBarrier` transitions, and reuses the same physical GPU texture for compatible transient resources whose recorded pass lifetimes do not overlap.
- Aliasing is restricted to single-mip, single-layer transient textures with known initialization: backends advertising `RhiDeviceCapabilities.SupportsOutOfPassTextureClear` initialize render/depth targets at ownership changes, and full `CopyTexture` destinations with a graph-known, shape-compatible source are initialized by the copy. Read-first, UAV, unsupported clear/descriptor, external-source, history, and cross-view resources retain dedicated allocations. Copy source and destination lifetimes include the copy pass and therefore cannot alias during a copy.
- Custom passes that need data from the previous frame must use `RenderGraphBuilder.DeclareHistoryTexture`, not rely on transient pool contents. The built-in `GiProbesA` and `GiProbesB` ping-pong textures are explicitly excluded from aliasing because their contents persist across frames.
- An alias handoff carries the preceding physical resource state forward before the next transition; this keeps the barrier stream synchronized with the actual reused handle. `RenderGraph.LastFrameResourceLifetimes` exposes resource intervals and physical handle IDs, while `LastFrameTransientMemory` reports estimated logical, peak-live, physical, and saved bytes plus the physical texture count. Estimates use the declared texture formats and dimensions; backend allocation alignment is not included.
- Resource, usage, copy, and pass-profile arrays grow on demand and retain capacity across frames. Barriers flush in declaration order in bounded batches — **0 managed allocations** after warm-up at a stable workload.
- Third-party and application passes implement the public `IRenderPass` interface and register via `AibouHostBuilder.AddRenderPass<T>()` with explicit ordering anchors (`Before`, `After`, `Stage`).

### 2. Forward, Deferred, and Hybrid Strategies
- `RendererOptions.Strategy` supports `Forward`, `Deferred`, and `Hybrid` (opaque G-buffer + forward transparent/NPR MToon).
- Material shaders are decoupled via `MaterialShadingModel` (`PbrMetallicRoughness`, `MToon`, `Unlit`, `Custom`), allowing PBR glTF assets and NPR VRM avatars to coexist in the same scene and receive unified lighting, shadows, and post-processing.

### 3. Virtualized Geometry & LOD Path
- `AibouMesh` stores conventional LOD levels (`MeshLod[]` with bounding spheres and screen-space error thresholds) **plus** an optional `MeshletClusterData` representation (64-vertex / 124-triangle clusters, bounding cones, and parent/child error DAG metadata).
- The GPU instance buffer layout (`GpuInstanceData`) uses bindless geometry buffer indices and indirect draw arguments (`DrawIndexedIndirectCommand`), ensuring a future GPU-driven visibility culling + meshlet/software-rasterization pass slots directly into the Render Graph without changing the asset or RHI resource model.

### 4. Ray Tracing & Temporal Rendering Path
- Every renderable instance carries `WorldMatrix` and `PreviousWorldMatrix`; animated instances carry both current and previous frame skinning palettes (`DeformationFrameData`).
- The Render Graph includes a motion-vector output target and jittered camera projection matrices (`TemporalState`), providing the foundation for TAA, FSR/DLSS/XeSS upscaling, and temporal denoising.
- `IRhiDevice` exposes `RhiAccelerationStructureHandle` and `RayTracingTier` capabilities; `AibouMesh` and `RenderInstance` reserve BLAS/TLAS handles so hybrid RT shadows/reflections/GI can be enabled per feature tier without coupling lighting exclusively to rasterization or RT.

## Consequences
- **Positive:** Independent passes compose cleanly; clear, verifiable architectural runway to Nanite-like virtualized geometry and Lumen-like hybrid RT lighting.
- **Negative:** Render Graph compilation adds a small fixed CPU cost per frame (~50–150 µs), mitigated by zero-alloc pooled graph structures.
