# Aibou Capability Matrix

## Overview

This matrix summarizes the engine capabilities present on `main` and their verification status. Each row states what the capability is, where it lives, and its principal limits. API details are documented in the C# XML documentation of the named types and in the linked guides; this page does not repeat them.

### Status values

| Status | Meaning |
|---|---|
| **Implemented** | The capability exists and is covered by automated tests. |
| **Implemented (opt-in)** | Implemented, but disabled unless the application enables or references it. |
| **Validated (bounded)** | Implemented and accepted against a documented evidence record, within the limits stated in that record. |
| **Partially implemented** | A usable subset exists; the remaining scope is listed in the row. |
| **Planned** | Not implemented. See the [Roadmap](roadmap.md). |

**Renderer push: 21/22 objectives met.** [Animated virtual geometry](rendering/r10.md) and [frame inspection](rendering/render-graph-diagnostics.md) passed on Windows D3D12 and Mesa software Vulkan. Cross-platform validation remains open: software Vulkan does not establish native Android GPU support.

### Reproducing renderer results

| Question | Evidence and limits |
|---|---|
| Which passes took GPU time? | [Frame report](rendering/render-graph-diagnostics.md) includes parallel graphics and async compute where supported. Unavailable queries are marked separately. CPU and GPU results can come from different frames. |
| Did a change cause a slowdown? | [Windowed profiles](rendering/render-graph-diagnostics.md#measuring-a-sequence-and-gating-regressions) give frame and pass percentiles, regression limits and sample counts. Paired smoke runs check dropped draws and pipeline misses, not hardware speed. |
| What did the GPU write? | [Live inspection](rendering/render-graph-diagnostics.md#inspecting-live-resource-contents) reads a selected texture or completed readback-buffer range. [Image comparison](rendering/frame-comparison.md) checks visual regressions. |
| What happens on a constrained device? | [Quality selection](graphics/device-quality.md) reports capability ceilings, fallback reasons and estimated target costs. Emulation exercises renderer decisions, not driver behavior, thermal limits or actual bandwidth. |

## Core and memory

| Capability | Status | Notes |
|---|---|---|
| Hosting, dependency injection, lifecycle, and frame middleware | **Implemented** | `AibouHostBuilder`, `IEngineSubsystem`, `IFrameMiddleware`. Services resolve on the cold path; the frame path performs no container lookups. See [Engine & Frame Lifecycle](frame-lifecycle.md). |
| Arenas, pools, fixed ring queues, and memory budgets | **Implemented** | `LinearArena`, `UnmanagedPool<T>`, `FixedRingQueue<T>`, `MemoryBudgetTracker`. See [Architecture](architecture.md#memory-domains-and-static-provisioning). |
| Zero steady-state engine managed allocations | **Implemented** | Enforced by allocation tests using `GC.GetAllocatedBytesForCurrentThread()`. See [Gameplay GC](gameplay-gc.md). |
| Persistent jobs and compiled dependency graphs | **Implemented** | `JobScheduler`, `JobGraph`; `EntityWorld` compiles per-phase dependency graphs from system access declarations. |

## RHI

| Capability | Status | Notes |
|---|---|---|
| Direct3D 12 backend | **Implemented** | `Aibou.RHI.D3D12`: hardware adapters and WARP; Direct, Compute, and Copy queues; bindless descriptors; indirect draw and dispatch; DXR 1.1 inline ray queries; HLSL compiled to DXIL with DXC. |
| Vulkan backend | **Implemented** | `Aibou.RHI.Vulkan` (`UseVulkanRHI`): HLSL compiled to SPIR-V with DXC, SPIR-V reflection, sub-allocated device memory, mesh-shader and KHR ray-query paths. The Linux platform renders through this backend. Native acceptance covers Windows Vulkan drivers and Mesa software Vulkan; native Android and mobile GPU drivers are not validated. |
| WebGPU backend | **Implemented** | `Aibou.RHI.WebGpu` (`UseWebGpuRHI`) for `browser-wasm`, using generated WGSL. Ray tracing, R6 volumetric media, and linear HALF capture are not available on this backend. |
| Explicit barriers, resource lifetime, and capability discovery | **Implemented** | `RHIResourceBarrier`, fence-retired deferred deletion, `RHIDeviceCapabilities` (shader model, ray-tracing and mesh-shader tiers, memory). GPU hard limits are enforced before backend allocation. |
| Metal backend | **Planned** | No macOS or iOS backend exists. |

## Shaders

| Capability | Status | Notes |
|---|---|---|
| C# shader authoring | **Implemented** | `[AibouShader]` and `[ShaderModule]` in `Aibou.Shaders`; `Aibou.Shaders.Generator` emits HLSL and WGSL. Repository guardrails reject raw shader sources in engine and sample code. See [Typed materials](rendering/typed-materials.md). |
| Compressed generated shader sources | **Implemented** | Generated HLSL and WGSL are embedded as Deflate-compressed UTF-8 data and decoded lazily on first use by `GeneratedShaderSourceCodec`, which also validates declared lengths and computes source fingerprints. |
| Shader-graph custom lighting | **Implemented** | `ShaderGraphBuilder.CustomLighting` compiles separate surface and lighting stages through the active backend's graph emitter and selects `ShadingModelId.Custom`. See [Material domains](rendering/material-domains.md). |
| Compilation caching and precompilation | **Implemented** | Compiled bytecode is cached by permutation key. `RendererBuiltInShaderRequests.ForRenderer` returns the exact compile requests for a renderer configuration, including those contributed by registered `IRendererFeature` instances, for offline precompilation. |

## Render graph and renderer

| Capability | Status | Notes |
|---|---|---|
| Render graph with transient resources and automatic barriers | **Implemented** | `RenderGraph`, `IRenderPass`. Built-in passes own their pipelines; the graph disposes disposable passes on shutdown. |
| Custom render passes | **Implemented** | `AddRenderPass` registers application passes without modifying engine assemblies. |
| Opt-in renderer features | **Implemented** | `IRendererFeature` satellites registered through `RendererOptions.AddFeature`: `Aibou.Rendering.Sprites` (`AddSprites`), `Aibou.Rendering.VirtualGeometry` (`AddVirtualGeometry`), `Aibou.Rendering.PathTracing` (`AddPathTracing`). See [Architecture](architecture.md#rendering-features). |
| Forward, Deferred, and Hybrid strategies | **Implemented** | `RenderStrategy` (default `Hybrid`). Deferred shades opaque standard PBR from a compact G-buffer with shadowed directional, clustered local, probe, and IBL lighting. NPR/MToon, custom-lighting, and transparent materials remain forward shaded. Unsupported configurations fail explicitly. |
| Multithreaded command recording | **Planned** | See the [Roadmap](roadmap.md). |

## Materials and lighting

| Capability | Status | Notes |
|---|---|---|
| PBR, HDR, shadows, and post-processing | **Implemented** | Metallic-roughness PBR, cascaded directional shadows, ACES tone mapping. Opt-in bloom, FXAA, color grading, and retro feedback (`RendererOptions.UsePostProcessing`, `UseRetroPipeline`). |
| NPR and MToon (VRM 1.0) | **Implemented** | Shade color, toony shift, rim lighting, matcap, and outlines. See [Toon profiles](toon-profiles.md) and [Cartoon rendering](cartoon.md). |
| Hair-on-face shadows and eyes through hair | **Implemented (opt-in)** | `RendererOptions.EnableHairShadow` with per-material cast and receive flags. Eye occlusion against other opaque surfaces requires the depth pre-pass. |
| Image-based lighting and clustered local lights | **Implemented** | SH9 diffuse and GGX-filtered specular from procedural or imported environments. Up to 1,024 point, spot, and area lights per scene (`RenderScene.MaxLocalLights`). |
| Studio lights and local shadows | **Validated (bounded)** | Area emitters, cookies, IES profiles, light linking, and a shared shadow atlas. See [R2](rendering/r2.md). |
| Physical lighting and imaging | **Validated (bounded)** | Photometric units, physical camera, exposure, and white balance. See [R1](rendering/r1.md). |
| Material presets and layered PBR | **Validated (bounded)** | See [R8](rendering/r8.md). |
| Retro rendering | **Implemented** | PS1, PS2, N64, Saturn, and 3dfx texture policies; affine UVs; vertex snapping; ordered dithering; indexed-palette sprites with palette cycling; integer upscaling. |

## Global illumination, ray tracing, and path tracing

| Capability | Status | Notes |
|---|---|---|
| Dynamic diffuse GI, radiance cache, and screen-space reflections | **Partially implemented** | Opt-in multi-bounce GPU transport on bindless HLSL 6.6 tiers with a persistent world-space radiance cache and denoising. Not a surface-cache or SDF GI equivalent; WebGPU retains raster lighting. See [R5](rendering/r5.md). |
| Hardware ray queries | **Implemented (opt-in)** | DXR 1.1 and Vulkan KHR ray queries with posed-mesh refits; CPU BVH reference. Not available on WebGPU. See [R3](rendering/r3.md) and [Hybrid reflections](rendering/hybrid-reflections.md). |
| Progressive path tracing | **Validated (bounded)** | `Aibou.Rendering.PathTracing`: CPU and GPU paths, MIS, rough dielectric transmission (glass), adaptive film, checkpoints, and Albedo, World Normal, Direct, Indirect, and Depth AOVs. Nested dielectrics are unsupported; geometry is static during the shutter. See [R4](rendering/r4.md). |
| Resumable movie delivery | **Validated (bounded)** | See [R11](rendering/r11.md#acceptance) and [Movie export](movie-export.md). Encoding requires FFmpeg. |

## Temporal, atmosphere, and outdoor rendering

| Capability | Status | Notes |
|---|---|---|
| Motion vectors, TAA, dynamic resolution, and denoising | **Validated (bounded)** | Per-view history on D3D12 and Vulkan; no vendor upscaler integration. See [R7](rendering/r7.md). |
| Sky atmosphere, volumetric fog, local fog volumes, light shafts, and clouds | **Validated (bounded)** | D3D12 and Vulkan. Not available on WebGPU; transparent surfaces do not receive volumetric fog. See [R6](rendering/r6.md). |
| Deferred decals | **Implemented** | Decal material domain. See [Material domains](rendering/material-domains.md). |
| Landscape, water, and PCG | **Implemented** | `Aibou.Rendering.Outdoors`: layered terrain recipes with spline carving and stamps, tile streaming with stitched LOD, outdoor decals and foliage, water surfaces with shared wave evaluation, and seeded tile-scoped PCG (`Aibou.Rendering.Outdoors.PCG`). Terrain and PCG generation run on the CPU; no landscape editor is provided. |
| Streamed outdoor scenes | **Validated (bounded)** | See [R9](rendering/r9.md). Uses synchronous mesh residency, not virtual geometry. |

## Geometry and animation

| Capability | Status | Notes |
|---|---|---|
| Screen-space-error LOD selection | **Implemented** | Multi-LOD meshes with camera-distance and SSE selection. |
| Virtual geometry | **Validated (bounded)** | `Aibou.Rendering.VirtualGeometry`: cluster cooking, bounded page residency, and skeletal and morph deformation. See [R10](rendering/r10.md). |
| Skeletal playback, blending, and morph targets | **Implemented** | `Aibou.Animation` has no renderer dependency; poses reach rendering through `IDeformationProvider`. |
| Animation graphs, IK, retargeting, spring bones, and variable-influence skinning | **Implemented** | See [Variable-influence skinning](skinning.md) and [Motion capture](animation-motion-capture.md). |
| Compute skin cache | **Implemented (opt-in)** | `RendererOptions.EnableComputeSkinCache`. |
| 2D vector animation | **Partially implemented** | See [Vector animation](animation-vector.md). |

## Visual effects

| Capability | Status | Notes |
|---|---|---|
| GPU and CPU particle effects | **Implemented (bounded)** | `Aibou.VFX`. `GpuVFXEffect` runs simulation once per frame; `VFXRenderPass`, registered with `RendererOptions.UseVFX`, draws sprites, ribbons, and lit mesh particles with scene lighting, emitter scalability, and optional scene-depth collision. The application owns GPU resources. See [VFX effects](vfx-effects.md) and [VFX memory](vfx-memory.md). |
| Visual fluids | **Implemented** | 2D and 3D grid fluids; 3D fluids render by world-space volume raymarching into the HDR target. See [VFX fluids](vfx-fluids.md). |

## Content

| Capability | Status | Notes |
|---|---|---|
| Runtime formats, typed handles, and dependency graph | **Implemented** | `AibouMesh`, `AibouMaterial`, `AibouSkeleton`, `AibouAnimationClip`, `AssetHandle<T>`, `.aiboubin`. |
| Asynchronous loading, streaming, caching, and custom providers | **Implemented** | `ContentManager`, `IContentProvider`. |
| glTF 2.0, VRM 1.0, and PMX import | **Implemented** | AOT-safe importers into canonical runtime assets, including multi-skin skeleton normalization. |
| Cooking and packaging | **Partially implemented** | `Aibou.Cooker` produces content-addressed cooked objects and indexed packages. See [Make and publish a game](jam.md#content-cooking). |

## Media and production

| Capability | Status | Notes |
|---|---|---|
| Timed media | **Implemented** | `Aibou.Media`: rational-rate timestamps, owned media buffers, and bounded queues; FFmpeg-backed decode through `Aibou.Plugin.FFmpeg`. See [Timed media](media.md). |
| Cinematic sequences | **Implemented** | `Aibou.Cinematics`: timecode, deterministic sequences, typed clips, camera shots, and events. See [Cinematics Wave 1](cinematics-wave1.md) and [Virtual production](virtual-production.md). |
| Compositing | **Implemented** | `Aibou.Compositing`. See [Compositing](compositing.md). |

## Platform, input, and web

| Capability | Status | Notes |
|---|---|---|
| Windows, Linux, and browser platforms | **Implemented** | `Aibou.Platform.Windows` (D3D12 or Vulkan), `Aibou.Platform.Linux` (Vulkan), `Aibou.Platform.Web` (`browser-wasm`, WebGPU). |
| Drag and drop | **Implemented** | Capability-based `IDataOffer` and `IDropTarget` in `Aibou.Platform`. An offer exposes formats and items only for the duration of the operation and is revoked afterward. |
| Navigation and cursors | **Implemented** | `IPlatformNavigation` maps application paths to the browser History API and opens external URLs; `PlatformCursor` selects the window cursor shape. |
| Progressive web app shell | **Implemented** | The Jam template's web head (`templates/Jam/Web/wwwroot`) ships a web app manifest, service worker, and default WebGPU boot splash. See [Make and publish a game](jam.md). |
| Unified input | **Implemented** | `Aibou.Input`: action maps, context stack, rebinding, and up to four local users. |

## UI, text, and accessibility

| Capability | Status | Notes |
|---|---|---|
| UI overlay batching | **Implemented** | `AddUiOverlay` with preallocated quad capacity; dropped quads are reported per frame. |
| Retained UI and surfaces | **Implemented** | `Aibou.UI`, `Aibou.Surfaces`, optional `Aibou.Plugin.Avalonia`. See [UI accessibility](ui-accessibility.md). |
| Text shaping and fonts | **Implemented** | `Aibou.Drawing.Fonts` with HarfBuzz and FreeType plugins. See [Typography](typography.md) and [Localization](localization.md). |

## Physics and networking

| Capability | Status | Notes |
|---|---|---|
| 3D physics (Jolt) | **Implemented** | `Aibou.Plugin.Jolt`. The native library is built from source against `jrouwe/JoltPhysics` `v5.3.0` by `scripts/build-aibou-jolt.ps1` (`aibou_jolt.dll`, `libaibou_jolt.so`, and `libaibou_jolt.a` for `browser-wasm`). See [Architecture](architecture.md#physics). |
| 2D physics (Box2D) | **Implemented** | `Aibou.Plugin.Box2D`. |
| Networking | **Partially implemented** | UDP, WebSocket, and WebRTC transports; replication, lockstep, and sharding. See [UDP transport](udp-network-transport.md) and [WebRTC and listen-server migration](webrtc-and-listen-server-migration.md). |

## Architectural risks

No architectural blockers are known for the current targets (.NET 11, Native AOT, D3D12, Vulkan, and WebGPU). The principal risk is Gen2 GC tail latency under unbounded gameplay allocation; see [Gameplay GC](gameplay-gc.md) and the historical measurements in [Evaluation](evaluation.md).

## See also

- [Architecture](architecture.md)
- [Roadmap](roadmap.md)
- [Diagnostics](diagnostics.md)
- [Performance baseline](performance-baseline.md)
