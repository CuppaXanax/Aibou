# ADR-0004: Decoupled Content Pipeline and Independent Animation Subsystem

## Status
Accepted

## Context
Many game engines leak source asset schemas (such as glTF node trees or FBX scene graphs) directly into runtime rendering structures, or tightly couple skeletal animation evaluation inside the renderer. Both choices break modularity, prevent offline cooking/streaming optimizations, and force a specific gameplay object model.

## Decision

### 1. Backend-Independent Content Subsystem (`Aibou.Content`)
- **Strict source vs. runtime separation:** Importers (`GltfAssetImporter`, `VrmAssetImporter`) parse source files and emit canonical Aibou runtime assets (`AibouMesh`, `AibouMaterial`, `AibouTexture`, `AibouSkeleton`, `AibouAnimationClip`, `AibouMorphTargetSet`, `AibouModel`).
- **Cooked binary format (`.aiboubin`):** Runtime assets support versioned binary serialization (`Magic = "AIBU"`, `SchemaVersion`, `AssetType`, payload) so offline cooking can precompute LODs, tangents, meshlets, and platform-optimal texture layouts.
- **Typed generational handles & dependency graphs:** Assets are referenced by `AssetHandle<T>` (`Id` + `Generation`). `ContentManager` tracks asset dependencies (`Model -> Mesh, Material, Skeleton, AnimationClip; Material -> Texture`), reference counts, asynchronous loading tasks (`LoadAsync<T>`), LRU eviction under `MemoryBudgetTracker`, and staged GPU upload requests (`GpuUploadScheduler`).
- **Replaceable providers:** `IContentProvider` abstracts asset byte streams (filesystem, cooked archive, virtual/procedural). Applications register custom providers via `AibouHostBuilder.AddContentProvider<T>()`.

### 2. Independent Animation Subsystem (`Aibou.Animation`)
- `Aibou.Animation` references only `Aibou.Core` (and shared immutable data contracts) — it has **zero** dependency on `Aibou.Rendering` or `Aibou.Rhi`.
- Supports skeletal hierarchy evaluation, keyframe interpolation (linear translation/scale, slerp rotation), cross-fade/layered pose blending, and morph target weight evaluation (including VRM 1.0 expression presets).
- **Double-buffered pose history:** `AnimationInstance` maintains both `CurrentBoneMatrices` and `PreviousBoneMatrices` (as well as current/previous morph weights) in unmanaged/pooled buffers.
- **Explicit renderer contract:** The renderer consumes `IDeformationProvider` (`TryGetDeformation(DeformationHandle, out DeformationFrameData)`) to fetch current/previous skinning palettes, morph weights, and animated world-space bounding spheres without owning animation state or dictating gameplay entities.

## Consequences
- **Positive:** Animation can run on worker threads, headless servers, or future compute shaders; VRM spring bones, IK, and animation graphs can be layered on top without touching the renderer; assets stream asynchronously without stalling frames.
- **Negative:** Requires explicit translation from source glTF/VRM schemas into canonical Aibou runtime types.

### 3. Deterministic cooking and desktop/web pak delivery
- A single `IAssetCooker` registry owns dispatch. The cooker builds a dependency graph, validates referenced paths and asset kinds, and keys reuse by source content hash, cooker identity/version, target, settings and dependency object hashes. Mtime-based reuse is not authoritative.
- Cooked objects are stored by SHA-256 of their cooked bytes. `cook-manifest.json` maps logical paths to object hashes, cooker identity, dependencies and target; packaging consumes those objects and emits only `package\content.pak` and its package manifest.
- Pak remains format version 1. Its trailing index records each payload's offset, compressed/uncompressed sizes, codec (`None`, `Zstandard` or `LZ4`), a log2 alignment byte, and the raw 32-byte SHA-256. Alignment defaults to 16 bytes; cookers may request larger powers of two (for example 4 KiB for future direct GPU uploads). A mapped file is mapped once and sliced, so per-entry 64 KiB alignment adds padding without helping view alignment.
- `Aibou.Content` owns codec IDs and the `None` implementation behind `IPakCodec`; `Aibou.Content.Compression` supplies Zstandard/LZ4 using Cysharp NativeCompressions. The cooker and Jam Windows host register those codecs at composition time; web does not reference the compression assembly. The configured feed lacks browser-wasm codec packages, so web assets use `None` and HTTP `Content-Encoding` for transfer compression. Browser-side entry decoding remains a known gap until a compatible codec provider is available.
- Reads decode to streams and verify the uncompressed raw hash as data is consumed. Opening a compressed entry without its codec provider fails with the codec name and the `Aibou.Content.Compression` package to reference.
- Cooker diagnostics use canonical MSBuild codes: AIBOU1001 missing reference, AIBOU1002 wrong asset kind, AIBOU1003 dependency cycle, AIBOU1004 invalid source, AIBOU1005 no cooker registered, and AIBOU1099 other cook or I/O failures.
- Reject timestamps as cache keys because preserved/copied mtimes can miss edits or trigger unnecessary work. Reject monolithic-only pak compression because it prevents independent streaming and CDN/range delivery; wave 2 may add alternate packaging layouts without changing the cooked-object contract.
- **Consequences:** cookers remain build-time-only, runtime hosts read one package format across targets, and later target-specific asset formats can replace passthrough cookers without changing cache or package contracts. Web currently downloads the package as a whole; CDN bundles and format conversion remain out of scope.

### 4. Runtime-ready texture, model, and audio objects
- `.png`, `.jpg`, `.jpeg`, `.tga`, and `.bmp` cook to `.ktx2`. Windows/Linux use BC7 sRGB for color, BC7 UNORM for linear color/data maps, BC5 linear for normal maps, and BC4 linear for explicitly single-channel standalone maps. Model texture material slots take precedence: base color and emissive are sRGB; metallic-roughness and occlusion are linear; normal maps use BC5. Shared source images referenced by slots with different color spaces are cooked as separate texture variants. Filename suffixes are only the standalone-texture fallback: `_normal`/`_normalmap`/`_nrm` selects BC5 and `_mask`/`_roughness`/`_metallic`/`_ao`/`_occlusion` selects BC4, with scalar data in the red channel (or grayscale). Packed multi-channel standalone maps must not use a scalar suffix. Web uses RGBA8 in v1 because WebGPU's `texture-compression-bc` feature is optional and no runtime texture transcoder is shipped. A follow-up can emit BC with an RGBA8 fallback selected from runtime capabilities, or adopt Basis Universal transcoding. All textures contain a full mip chain; KTX2 level payloads are 8-byte aligned and cooked objects request 16-byte alignment.
- `.glb`, `.vrm`, and `.pmx` cook to `.aiboubin`, reusing the v1 binary codec and storing precomputed LODs, meshlets, and smoothed normals. Runtime loading of this extension reads the package directly without invoking an importer or geometry preprocessor.
- `.wav` and Vorbis `.ogg` cook to `.opus` as Ogg Opus at 48 kHz, preserving mono or stereo channels. Mono is encoded at 64 kbit/s and stereo at 128 kbit/s. WAV input is limited to mono/stereo 16-bit PCM. The managed runtime decoder is shared across desktop and browser audio devices; procedural/streamed audio can use `LoadPcmSound` without encoding it back into an asset.
- Cooked logical paths retain their directory and replace the source extension; the existing cooker records content hashes, dependencies, and 16-byte object alignment. The renderer consumes KTX2 level bytes directly through the RHI. BC compression on Web is intentionally not emitted until the target guarantees the required feature.
