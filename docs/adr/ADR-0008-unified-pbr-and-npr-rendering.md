# ADR-0008: Unified PBR and Stylized NPR Rendering Architecture

## Status
Accepted (Architectural Blueprint)

## Context
Aibou must support **both** photorealistic physically based rendering (PBR, subsurface scattering, IBL, hybrid ray tracing) **and** production-grade stylized non-photorealistic rendering (NPR — cel shading, MToon, comic halftones/crosshatching, inked outlines, and palette-faithful color).

Most engines treat NPR as an afterthought bolted onto a PBR pipeline (e.g., hacking post-process filters on top of fused HDR `SceneColor`, or cannibalizing PBR GBuffer channels for stencil flags). Conversely, bespoke toon-only renderers box out photorealistic materials and lighting.

Informed by Tango Gameworks' production Deferred Toon Renderer architecture (*"3D Toon Rendering in 'Hi-Fi RUSH'"*, GDC 2024; UNREAL FEST 2023 TOKYO), this ADR defines the six RenderGraph and RHI primitives required so Aibou excels at both NPR and PBR without compromising either.

## Decision

### 1. Layer-Separated Transient Lighting & Shadow Buffers
Do **not** fuse all lighting, shadow, AO, GI, and reflection contributors directly into `SceneColor` during early passes. Keep them as discrete transient `RenderGraph` textures:
- Direct lighting + shadow-source metadata (e.g., `R11G11B10F` color + `R8_UINT` shadow-source ID, or `RGBA16F` with Alpha shadow-type ID)
- Dynamic shadow mask & optional **Shadow-Only Lights** (casters that write shadow IDs without adding diffuse/specular)
- Capsule / blob shadow mask (decoupled from SSAO)
- Volume-projected Static Shadow Maps (art-directable baked depth projections requiring no Lightmap UVs)
- SSAO, probe GI (configurable SH order: L2 SH for PBR; L0 directionless 1-texture ambient for NPR), and mipmapped SSR

**How both paths coexist:**
- **PBR composition pass** integrates these transient buffers physically with energy conservation.
- **NPR composition pass** reads the exact same transient buffers to arbitrate shadow overlaps and stylize each layer independently — e.g., halftone dots on lit/bright layers (GI, SSR, bloom, fog) and diagonal hatching on shadow/dark layers (shadows, SSAO, capsule shadows), using **world-space UVs** (reconstructed from depth) on geometry so patterns stay anchored to surfaces without camera swimming, and **screen-space UVs** on depthless passes (bloom, fog, SSR).

### 2. First-Class Per-Pixel Material Feature Bits (No PBR Channel Cannibalization)
Avoid hijacking PBR GBuffer channels (Metallic/Specular/AO) or paying an extra geometry pass for `CustomStencil`.
- Reserve a compact **`ShadingModelID` + per-material Feature/Skip Bitmask** (8–16 bits in the GBuffer or Visibility Buffer material table).
- PBR materials retain full Metallic/Specular/Roughness/AO precision.
- NPR (and hybrid) materials emit zero-extra-pass flags (`CHARACTER_MASK`, `SKIP_DEPTH_OUTLINE`, `SKIP_NORMAL_OUTLINE`, `SKIP_SSAO`, `SKIP_STATIC_SHADOW`, `SHADE_MASK`) directly during the Base Pass.

### 3. Hybrid Forward + Deferred Evaluation
- Allow materials to evaluate hero key lights directly in the Base Pass (fast look-dev, custom shadow thresholds, baked face-shadow maps) while still participating in deferred probe GI, shadows, decals, and stylized post-composition.

### 4. Volume-Driven Spatial Shading with Early-Stencil Deduplication
- Support deferred bounding-box volume passes (using a reserved sandbox stencil bit + `EarlyDepthStencil` to prevent overlap overdraw) for localized artistic control:
  - **Shadow Color Volumes:** Sample artist-authored 3D LUTs in local `[0,1]^3` volume space for spatially varying shadow hues.
  - **Ambient Cubemap Volumes:** Sample hand-painted directional ambient cubemaps per region.
  - **Local PBR/Grading Volumes:** Reuse the exact same volume mechanism for localized PBR exposure/GI/grading overrides.

### 5. Dual-Path, Opt-In Outline Infrastructure
- **Characters & hero assets:** Mesh-level **inverted-hull backface extrusion** (with smoothed normals / vertex-color width control) to prevent distant silhouettes from crushing to black, tagged with `CHARACTER_MASK` to skip screen-space outlines.
- **Environments:** Dedicated **2×2 Laplacian** Depth + World-Normal edge pass (matching Sobel visual fidelity at lower cost) with distance-faded alpha and per-material `SKIP_*_OUTLINE` feature bits. Pure-PBR scenes skip both passes at zero cost.

### 6. Pluggable Display Transforms & Post-Processing
- Never hard-wire ACES Filmic into the renderer — ACES's toe/shoulder S-curve desaturates bright emissives and shifts hues on flat cel palettes.
- Expose **Tonemapping** (ACES/AgX for PBR; hue-preserving/neutral/custom-LUT transforms for NPR), **Bloom**, **Fog**, and **Motion Blur** as swappable `IRenderPass` nodes with explicit `PreTonemap` and `PostTonemap` stages.

## Consequences
- **Positive:** One `RenderGraph` and one lighting/shadow infrastructure serves photorealistic PBR, VRM MToon, and comic-book NPR at 60+ FPS with zero extra geometry passes for per-material masks.
- **Negative:** Keeping lighting/shadow layers separated increases transient VRAM bandwidth until aliased cleanly in `RenderGraph` (mitigated by `R11G11B10F`/`R8_UINT` compact formats and transient texture pooling).

## Shader variant shipping

Packaged games ship a cook-time `ShaderSet` describing their shader assets,
material permutations, pass/effect target layouts and named capability tiers.
Enumeration is deterministic and does not infer hardware coverage from WARP or
another single device. Dynamic permutations are explicit extras. The build-time
`Aibou.Shaders.Cooker` API compiles each backend through its existing
`IShaderCompiler` and emits the existing AHS1 archive. WGSL is flattened and
encoded in managed code; browser execution is still required to validate the GPU
pipeline. The content cooker discovers material assets and reads an optional
source-generated `Shaders.aiboushaders` configuration for renderer options,
capability tiers, source overrides and explicit extras. It emits one target
archive at `Shaders/shaders.bin` as an ordinary cooked object. Native tier
defaults enumerate every combination of mesh shaders, ray tracing and Shader
Model 6.6; smoke hardware does not determine archive contents. Publish runs one
strict Windows software or browser smoke pass against the cooked archive and
reports missing variant identities. No runtime compiler fallback or capture
branch exists in the jam template; the cooker is build-time-only and is not
referenced by player projects.

The cook file is an explicit source-generated DTO, not a serialization of
`RendererOptions`; unknown fields fail with AIBOU source diagnostics. The
archive records canonical shader-relevant renderer settings and capability
tiers, and runtime creation rejects option drift or an uncovered active device.
Content-relative logical material names and resolved dependency bytes keep
archive identities independent of the checkout path. DXC identity participates
in the content cook cache key.

## Wave 1 implementation
- Material instances expose eight texture slots: `BaseColor`, `Normal`, `Emissive`, `MetalRough`, `Ramp`, `Ilm`, `SdfFace`, `Custom0`. `IlmChannelLayout.Genshin` uses ILM alpha as the ramp row; `GuiltyGear` uses it as a full-surface ink mask; `Custom` leaves alpha to shader graphs. Hair highlights use `HairSpecColor` and optional `Custom0` shift noise, independently of rim color. `ThresholdShadows`, `ToonLocalLights`, and `FlatAmbient` select toon-specific lighting behaviors.
- Set `MaterialInstance.ReceiveSsao = false` to exclude that material from SSAO without another render target. Use `RenderStateKey.CreateStencilWrite(mask)` and `CreateStencilTest(compare, mask)` with `MaterialInstance.StencilRef` to mask hair and eyes.
- Set a material's `OutlineWidth` above zero to draw its inverted-hull outline. Both content-material and GPU-parameter defaults use zero width. Position-welded normals are uploaded separately and applied to skinned/morphed hulls without consuming the secondary UV channel. Set `OutlineColor` (null defaults to `ShadeColor * 0.25`) and `OutlineLightingMix` to control ink; alpha-tested hulls write all four scene targets and exclude ink from AO.
- Set `RendererOptions.EnableScreenSpaceOutlines` or `RenderScene.ScreenSpaceOutlineStrength > 0` for depth-normalized Sobel ink. `RenderScene.ScreenSpaceOutlineColor` controls scene ink; `MaterialInstance.DisableScreenSpaceOutline` excludes individual materials, including their hulls.
- Imported meshes upload all interleaved position/normal morph targets. Every target active in either frame contributes to deformation and motion vectors. Eight index/weight pairs fit inline; additional pages follow the sorted objects in the same storage buffer (128 MiB portable binding budget). The compute skin cache stores the previous skinned position in the otherwise unused blend weights. Outlines instead evaluate both frames from the source hull normals. A render instance can set `HeadForward` and `HeadRight` for face SDF shading; zero falls back to mesh world orientation.
- WebGPU stores 32 bytes per vertex per morph target in one delta buffer per primitive. Split primitives above 4,194,304 vertex-target pairs before upload to fit the 128 MiB storage binding limit.
- Custom lighting graphs can sample Ramp/ILM textures from either UV set, use vertex color and screen/depth inputs, and add point/spot radiance with `LocalLightsPbr()` or `LocalLightsToon()`.

## References
- Kosuke Tanaka & Takashi Komada (Tango Gameworks), *"3D Toon Rendering in 'Hi-Fi RUSH'"*, GDC 2024 ([Slides PDF](https://media.gdcvault.com/gdc2024/Slides/GDC+slide+presentations/Tanaka_Kosuke_3D_Toon_Rendering.pdf), [Video](https://www.youtube.com/watch?v=gdBACyIOCtc)).
- Kosuke Tanaka & Takashi Komada, *"『Hi-Fi RUSH』開発事例 グラフィックスと最適化紹介"*, UNREAL FEST 2023 TOKYO ([Slides](https://www.docswell.com/s/EpicGamesJapan/54QENW-UE_UF23T_TangoGameworks_1), [GameMakers Report](https://gamemakers.jp/article/2023_08_01_46072/)).
