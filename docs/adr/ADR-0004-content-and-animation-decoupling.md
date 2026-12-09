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
