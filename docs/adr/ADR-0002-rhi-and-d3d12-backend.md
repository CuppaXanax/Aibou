# ADR-0002: Rendering Hardware Interface (RHI) and Direct3D 12 Backend

## Status
Accepted

## Context
Aibou requires a low-overhead Rendering Hardware Interface (RHI) that exposes modern explicit GPU control (Vulkan / Direct3D 12 class) while remaining backend-replaceable and credible for future UE5-class features (GPU-driven rendering, mesh shaders, hardware ray tracing).

The prototype target platform is Windows on ARM64 (`win-arm64`) with DXC installed.

## Decision

### 1. Explicit, Handle-Based RHI Contract (`Aibou.Rhi`)
- All GPU resources are represented as lightweight value-type handles (`RhiBufferHandle`, `RhiTextureHandle`, `RhiPipelineHandle`, `RhiAccelerationStructureHandle`) — no managed heap object per resource binding.
- **Explicit synchronization & barriers:** Command lists accept explicit `RhiResourceBarrier` transitions (`Undefined`, `Common`, `VertexAndConstantBuffer`, `ShaderResource`, `UnorderedAccess`, `RenderTarget`, `DepthWrite`, `CopySource`, `CopyDest`, `Present`).
- **Multi-queue model:** `IRhiDevice` exposes `Graphics`, `Compute`, and `Transfer` (Copy) queues with timeline-style `RhiFenceHandle` synchronization.
- **Bindless-first descriptor model:** All shader-accessible buffers and textures receive a `uint` `BindlessIndex` from a global shader-visible descriptor heap (`ResourceDescriptorHeap` in SM 6.6 / bindless root table), allowing GPU-driven indirect draws and material tables to index resources without per-draw descriptor set rebinding.
- **Indirect & modern execution:** `IRhiCommandList` includes `DrawIndexedIndirect`, `DispatchIndirect`, and capability-gated `DispatchMesh` and `IRhiRayTracingCommandList` (`BuildAccelerationStructure`, `TraceRays`).
- **Feature tiers:** `RhiDeviceCapabilities` reports adapter identity, VRAM budget, Shader Model, Bindless tier, Mesh Shader tier, Ray Tracing tier, and WARP/software fallback status.

### 2. Direct3D 12 Primary Backend (`Aibou.Rhi.D3D12`)
- Direct3D 12 is selected as the primary prototype backend for Windows ARM64, providing native graphics support and deterministic WARP software adapter fallback for headless CI and automated testing.
- Direct COM interop via `TerraFX.Interop.Windows` (or direct blittable COM vtable structs) ensures zero-allocation calls and full Native AOT compatibility without runtime marshaling overhead.
- Shaders are authored in HLSL (SM 6.0 / 6.6) and compiled via `dxc.exe` (with disk-cached DXIL bytecode and reflection metadata).

## Consequences
- **Positive:** Minimal abstraction overhead over D3D12; direct architectural alignment with Vulkan (`VK_EXT_descriptor_indexing`, timeline semaphores, `vkCmdDrawIndexedIndirectCount`); full Native AOT compatibility.
- **Negative:** Requires explicit barrier tracking (delegated to `RenderGraph` in `Aibou.Rendering` so gameplay/pass authors rarely write raw barriers manually).
- **Deferred:** Vulkan backend implementation is deferred, though all `Aibou.Rhi` contracts are designed to map 1:1 to Vulkan 1.3.
