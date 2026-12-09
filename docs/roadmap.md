# Staged Roadmap Toward AAA-Class Rendering & Engine Capabilities

This roadmap outlines the technical progression from the Aibou prototype to UE5-class rendering and production readiness, including dependencies and key risks.

## Stage 1: Prototype Foundation (Current — Demonstrated)
- Core hosting/DI, static memory provisioning (`LinearArena`, `UnmanagedPool<T>`, `FixedRingQueue<T>`), memory budgets, and frame telemetry.
- Explicit Direct3D 12 RHI (`Aibou.Rhi.D3D12`) with bindless descriptor heap, multi-queue, fences, and DXC compilation.
- Extensible Render Graph with automatic barrier synthesis and custom pass injection.
- PBR + MToon materials, directional shadows, HDR post-processing, motion-vector infrastructure, and conventional LOD selection.
- Decoupled content pipeline (`.aiboubin`), async loading, custom providers, glTF 2.0 + VRM 1.0 importers.
- Independent animation subsystem (skeletal playback, blending, morph targets, prev/curr pose contracts).
- Single-implementation Native AOT COM-inspired ABI with Rust and C++ consumers.

## Stage 2: GPU-Driven Rendering & Advanced Lighting (Months 2–4)
- **Dependencies:** Stage 1 bindless heap, `ExecuteIndirect`, and Render Graph.
- **Deliverables:**
  - Two-phase Hi-Z occlusion culling compute pass emitting `DrawIndexedIndirect` argument buffers.
  - Clustered Forward+ / Deferred lighting with tiled light culling and full IBL (prefiltered environment maps + BRDF LUT).
  - Cascaded Shadow Maps (CSM) / Virtual Shadow Maps (VSM) page table foundation.
  - Full TAA resolve pass consuming Stage 1 motion vectors and projection jitter; plugin hooks for FSR 3 / XeSS / DLSS.
  - GPU compute skinning & morph-target deformation pass writing directly into resident vertex buffers.
- **Risks:** Driver variance in `ExecuteIndirect` and SM 6.6 wave intrinsics across GPU vendors; requires automated GPU frame-diff CI.

## Stage 3: Virtualized Geometry (Nanite-Class) & Streaming (Months 5–8)
- **Dependencies:** Stage 2 GPU-driven culling, async transfer queue, `.aiboubin` offline cooker.
- **Deliverables:**
  - Offline meshlet DAG builder (METIS-style cluster partitioning, edge-collapse simplification, parent/child screen-space error bounds).
  - Virtualized geometry page cache & GPU feedback buffer driving async Copy-queue streaming.
  - Visibility Buffer (VisBuffer) pass with hybrid Hardware Mesh Shaders (`DispatchMesh`) + Compute Software Rasterizer for sub-pixel triangles.
  - Material evaluation pass resolving VisBuffer triangle IDs into PBR/MToon shading via bindless material tables.
- **Risks:** High complexity in cluster crack-free LOD transitions and deformed/skinned virtualized geometry; memory bandwidth pressure on integrated/ARM GPUs.

## Stage 4: Hardware & Hybrid Ray Tracing (Months 9–12)
- **Dependencies:** Stage 2 GPU skinning, Stage 1 `IRhiRayTracingCommandList` contracts.
- **Deliverables:**
  - DXR 1.1 inline ray queries (`RayQuery`) and ray-generation pipelines.
  - Async BLAS building/refitting (for skinned/morphed meshes) and per-frame TLAS rebuilds.
  - Hybrid lighting tiers: Tier 0 (raster + SDF/probe GI), Tier 1 (RT shadows + reflections), Tier 2 (RT diffuse/specular GI + ReSTIR), Tier 3 (reference path tracer).
  - Spatiotemporal variance-guided filtering (SVGF / NRD-style denoiser) consuming Stage 1 motion vectors and depth/normal history.
- **Risks:** Hardware RT availability and BVH refit cost on mobile/ARM64 GPUs; requires graceful feature-tier degradation.

## Stage 5: Cross-Platform Vulkan Backend & Ecosystem Tooling (Months 12+)
- **Dependencies:** Stable `Aibou.Rhi` contract.
- **Deliverables:**
  - `Aibou.Rhi.Vulkan` (Vulkan 1.3, `VK_KHR_dynamic_rendering`, `VK_EXT_descriptor_indexing`, timeline semaphores, SPIR-V via DXC).
  - Offline asset cooker CLI (`aibou-cook`) with incremental dependency graph builds.
  - Animation graph compiler, IK solvers, retargeting, and VRM 1.0 spring-bone physics.
  - Automated Native AOT ABI compatibility verifier and C#/Rust/C++ projection generator.
