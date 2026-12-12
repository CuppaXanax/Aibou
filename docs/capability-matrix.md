# Aibou Rendering & Engine Capability Matrix

This matrix distinguishes **demonstrated (implemented & verified)** capabilities in the prototype from **partially implemented**, **architected / planned**, and **architecturally blocked** features.

| Domain | Capability | Status | Notes & Evidence |
|---|---|---|---|
| **Core & Memory** | ASP.NET Core-style hosting, DI, lifecycle, middleware | **Implemented** | `AibouHostBuilder`, `IEngineSubsystem`, `IFrameMiddleware`; cold-path resolution, zero hot-path DI lookup. |
| **Core & Memory** | Statically provisioned arenas, pools, fixed ring queues | **Implemented** | `LinearArena`, `UnmanagedPool<T>`, `FixedRingQueue<T>`, `MemoryBudgetTracker`. |
| **Core & Memory** | Zero steady-state engine managed allocations | **Implemented** | Verified via `GC.GetAllocatedBytesForCurrentThread()` in benchmark suite. |
| **RHI** | Direct3D 12 backend (HW adapter + WARP fallback) | **Implemented** | `Aibou.Rhi.D3D12` using `TerraFX.Interop.Windows` + `dxc.exe` shader compilation. |
| **RHI** | Graphics, Compute, and Transfer queues + fences | **Implemented** | Separate D3D12 Direct, Compute, and Copy queues with fence synchronization. |
| **RHI** | Explicit resource barriers & lifetime management | **Implemented** | `RhiResourceBarrier` + deferred deletion ring retired by GPU fence values. |
| **RHI** | Bindless descriptor heap & root constants | **Implemented** | Global shader-visible CBV/SRV/UAV heap with `BindlessIndex` handles. |
| **RHI** | Indirect draw / dispatch (`DrawIndexedIndirect`, `DispatchIndirect`) | **Implemented** | Exposed in `IRhiCommandList` and backed by D3D12 `ExecuteIndirect` command signatures. |
| **RHI** | Hardware capability discovery & feature tiers | **Implemented** | `RhiDeviceCapabilities` queries D3D12 feature levels, SM, RT tier, Mesh Shader tier, VRAM. |
| **RHI** | Shader compilation, caching, and reflection | **Partially Implemented** | DXC HLSL→DXIL compilation + on-disk bytecode cache + permutation key hashing; full SPIR-V cross-compilation planned. |
| **RHI** | Vulkan backend | **Planned** | `Aibou.Rhi` is backend-agnostic; Vulkan 1.3 implementation deferred per Non-Goals. |
| **Render Graph** | Extensible Render Graph with transient resources & barriers | **Implemented** | `RenderGraph`, `IRenderPass`, automatic barrier synthesis, transient texture pooling. |
| **Render Graph** | Independently authored custom rendering passes | **Implemented** | Demonstrated in ReferenceApp without modifying core engine assemblies. |
| **Render Graph** | Forward, Deferred, and Hybrid strategies | **Partially Implemented** | Forward+ and Hybrid (opaque + forward NPR MToon) active; full tiled/clustered Deferred G-Buffer lighting pass planned. |
| **Materials & Lighting** | PBR (metallic-roughness), HDR, shadows, post-processing | **Implemented** | Directional shadow map, PBR shading, HDR ACES tone mapping + post-FX pass. |
| **Materials & Lighting** | NPR MToon shading model (VRM 1.0) | **Implemented** | Shade color/shift/toony, rim lighting, matcap hook, outline support. |
| **Materials & Lighting** | Shader-graph custom lighting | **Implemented** | `ShaderGraphBuilder.CustomLighting` emits separate HLSL/WGSL surface and lighting stages; registering the graph selects `ShadingModelId.Custom`. |
| **Post-Processing** | Opt-in bloom, FXAA, color grading, and retro feedback | **Implemented** | `RendererOptions.EnableBloom`, `EnableFxaa`, and `EnableRetroPost` default to false. `RenderScene` configures bloom threshold/intensity/soft knee, vignette strength, a 256×16 RGBA color-grading strip (`ColorGradingLut`/`ColorGradingLutIntensity`), and retro dithering/feedback. Bloom uses a five-level, soft-knee 13-tap HDR pyramid with first-level Karis weighting. FXAA operates on tonemapped sRGB color and is bypassed when dithering is active; PS2 feedback glow extracts bright HDR history before final quantization. |
| **Retro Rendering** | Mip-aware N64 filtering, affine UVs, vertex snapping, ordered dithering | **Implemented** | `g.SampleN64ThreePoint(texture, uv)` and `g.AffineUv0()` compile to C#-generated HLSL/WGSL; `RenderScene.VertexSnapResolution` snaps geometry to a virtual screen grid. `RetroPostMode` selects PS1 RGB555, 3dfx 2×2 ordered dither (optional `RetroDedither` 4×1 filter), or PS2 interlacing. `RendererOptions.InternalWidth`/`InternalHeight` automatically route low-resolution 3D through `IntegerUpscalePass`. |
| **Retro Rendering** | Indexed-palette 2D sprites | **Implemented** | `SpriteTexture` accepts an `R8_UNorm` or `R8_UInt` index texture plus an optional 256×1 RGBA8 `PaletteTexture`; `SpriteBatch` selects the palette without duplicating index textures. |
| **Materials & Lighting** | Image-based lighting (IBL) & multi-light clustering | **Partially Implemented** | Hemispheric/ambient IBL approximation implemented; prefiltered cubemap/BRDF LUT & clustered light grid planned. |
| **Temporal & Upscaling** | Motion vectors, jittered projection, prev/curr transforms & poses | **Implemented (Infra)** | Prev/curr world matrices & bone palettes plumbed through Animation→Renderer; velocity buffer pass active. Full TAA/FSR/DLSS resolve pass planned. |
| **Virtualized Geometry** | Conventional LOD selection (screen-space error) | **Implemented** | Multi-LOD mesh representation + camera-distance/SSE LOD selector demonstrated in ReferenceApp. |
| **Virtualized Geometry** | Meshlets, cluster DAG, GPU-driven culling, SW rasterization | **Planned (Architected)** | `MeshletClusterData` layout, bindless geometry buffers, and `ExecuteIndirect` are in place; full Nanite-class streaming & SW rasterizer are staged on roadmap. |
| **Ray Tracing** | BLAS/TLAS handles, capability tiering, hybrid RT hooks | **Planned (Architected)** | `RhiAccelerationStructureHandle` and `IRhiRayTracingCommandList` contracts defined; hardware DXR BLAS/TLAS build & denoising staged on roadmap. |
| **Content** | Decoupled runtime formats (`.aiboubin`), typed handles, dep graph | **Implemented** | `AibouMesh`, `AibouMaterial`, `AibouSkeleton`, `AibouAnimationClip`, `AssetHandle<T>`. |
| **Content** | Async loading, streaming, caching, eviction, custom providers | **Implemented** | Demonstrated live async loading during rendering + custom `IContentProvider` in ReferenceApp. |
| **Content** | glTF 2.0 and VRM 1.0 importers | **Implemented** | Native AOT-safe `System.Text.Json` + binary chunk importers into canonical Aibou runtime assets. |
| **Animation** | Independent skeletal playback, interpolation, blending, morph targets | **Implemented** | `Aibou.Animation` with zero renderer dependency; double-buffered poses via `IDeformationProvider`. |
| **Animation** | Animation graphs, IK, retargeting, VRM spring bones, GPU skinning | **Planned (Architected)** | Contract boundaries (`IDeformationProvider`) support CPU or GPU compute evaluation without renderer redesign. |
| **Native Interop** | Single-implementation Native AOT COM-inspired ABI | **Implemented** | `Aibou.Interop.Native` (`Aibou.Native.dll`) with `IAibouUnknown` vtables, GUID versioning, Rust & C++ consumers. |
| **Blocked Features** | None identified | **None Blocked** | No fundamental architectural blockers identified in C#/.NET 10 + Native AOT + D3D12. Key risk area is Gen2 GC tail latency under extreme gameplay allocation spikes (measured in evaluation). |
