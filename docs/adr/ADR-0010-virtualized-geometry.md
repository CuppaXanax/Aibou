# ADR-0010: Virtualized Geometry Architecture (Cluster DAG, GPU Culling, Hybrid VisBuffer & Streaming)

## Summary
This blueprint defines **ADR-0010** for Aibou (C#/.NET 11, Direct3D 12 SM 6.6, desktop and mobile GPUs), synthesizing **Unreal Engine 5 Nanite** (Karis, SIGGRAPH 2021), **Bevy Virtual Geometry** (`bevyengine/bevy`), and **meshoptimizer `clusterlod`** (`zeux/meshoptimizer`). It extends Aibou's existing `MeshletCluster`, `.aiboubin` binary codec, bindless D3D12 RHI, and ADR-0008 unified PBR/NPR pipeline into a production virtualized geometry stack that is deadlock-free on mobile GPUs and avoids optional D3D12 SM 6.6 feature traps.

---

## 1. Offline Cluster DAG Construction

### 1.1 Meshlet Partitioning (`64v / 124t`)
- **Target bounds:** `MaxVertices = 64`, `MaxTriangles = 124` (with `MinTriangles = 42` for spatial splits).
  - *Why 64v/124t over Bevy's 256v/128t (`bevyengine/bevy:crates/bevy_pbr/src/meshlet/from_mesh.rs:348`)?* 64 vertices + 124 triangles fits natively inside D3D12 Mesh Shader threadgroup output limits (64v/126t or 64v/124t on desktop and mobile GPUs), keeps TGSM footprint minimal in the 128-thread compute SW rasterizer (64 `float3` projected verts = 768 bytes), and leaves `triangleId` within 7 bits (`0..123`).
- **Algorithm:** Partition LOD 0 via `meshopt_buildMeshletsFlex` / `meshopt_buildMeshletsSpatial` (`zeux/meshoptimizer:demo/clusterlod.h:703-717`) or METIS recursive bisection (`UFactor = 1`, undershooting target by ~2% to prevent overflow, as in `bevyengine/bevy:crates/bevy_pbr/src/meshlet/from_mesh.rs:319-329`). Build a position-only vertex remap (`meshopt_generatePositionRemap`) first so UV/normal seams do not fragment topological adjacency.

### 1.2 Cluster Grouping & Boundary-Locked Simplification
1. **Graph Partitioning:** Build a cluster adjacency graph weighted by shared position-remapped vertices (plus optional spatial proximity) and partition active clusters into groups of **8–16 clusters** (Nanite uses 8–32; Bevy uses `TARGET_MESHLETS_PER_GROUP = 8` via METIS `UFactor = 200` in `bevyengine/bevy:crates/bevy_pbr/src/meshlet/from_mesh.rs:24,415-425`; `clusterlod` uses `meshopt_partitionClusters` with `partition_size = 16`, up to 21 max, in `zeux/meshoptimizer:demo/clusterlod.h:20-23,712`).
2. **Boundary Locking:** Before simplifying each group, mark every vertex shared between two *different* groups in a per-vertex `locks[]` bitmask (`meshopt_SimplifyVertex_Lock`), and mark UV/material discontinuity seams with `meshopt_SimplifyVertex_Protect` (`zeux/meshoptimizer:demo/clusterlod.h:763-776,799`). Because inter-group boundary edges are locked, internal edges collapse freely while sibling clusters stay watertight against neighboring groups.
3. **Simplification:** Merge group triangles and run `meshopt_simplifyWithAttributes` targeting `50%` triangle reduction (`meshopt_SimplifySparse | meshopt_SimplifyErrorAbsolute | meshopt_SimplifyErrorClamped`, `zeux/meshoptimizer:demo/clusterlod.h:459-473`).
   - If reduction stalls (`simplified > 85%` of merged in `clusterlod.h:720,822`, or `> 60%` in `from_mesh.rs:27`), fall back to permissive/sloppy simplification (scaling error by `2.0x`), or mark the group **terminal** (`error = FLT_MAX`).
   - Re-partition simplified triangles into new parent meshlets (`~4–8` clusters) and repeat until 1 root cluster remains.

### 1.3 Monotonic Error Bounds & Crack-Free LOD Cut
- **Monotonicity Invariant:** Every group $G$ computes a conservative merged bounding sphere and monotonic error from its constituent child clusters (`zeux/meshoptimizer:demo/clusterlod.h:249-259,817-831`; `bevyengine/bevy:crates/bevy_pbr/src/meshlet/from_mesh.rs:146-152`):
  $$S_G = \text{MergeSpheres}(\{S_c : c \in G\}), \qquad E_G = \max\!\left(\max_{c \in G} E_c,\; e_{\text{simplify}}(G)\right)$$
  All newly created parent clusters inherit $S_G$ and $E_G$ as their `refined` (child-group) bounds.
- **Screen-Space Error Projection (rotationally invariant, perspective):**
  $$\text{SSE}(S, E) = \frac{E \cdot s_{\text{world}}}{\max(\| \mathbf{c}_{\text{world}} - \mathbf{p}_{\text{cam}} \| - r_{\text{world}},\; z_{\text{near}})} \cdot \frac{P_{11}}{2} \cdot H_{\text{output}}$$
  *(Verified in `bevyengine/bevy:crates/bevy_pbr/src/meshlet/cull_shared.wesl:13-37` and `zeux/meshoptimizer:demo/clusterlod.h:106-116`; measure against output height $H_{\text{output}}$ so upscalers receive full-res geometry detail.)*
- **Crack-Free Cut Rule:** A cluster $c$ (belonging to parent group $P$ and refined from child group $R$) is rendered **if and only if**:
  $$\text{SSE}(S_P, E_P) \ge \tau \quad \land \quad \big(R = -1 \;\lor\; \text{SSE}(S_R, E_R) < \tau\big)$$
  where $\tau \approx 1.0\text{ px}$ (`zeux/meshoptimizer:demo/clusterlod.h:137-143`; `bevyengine/bevy:crates/bevy_pbr/src/meshlet/cull_bvh.wesl:44-46` & `cull_clusters.wesl:45-47`). Because all clusters in $G$ evaluate the identical $(S_G, E_G)$ tuple and share locked boundaries, a group switches atomically with zero cracks.

---

## 2. GPU-Driven DAG Traversal & Culling

### 2.1 BVH8 Multi-Pass Traversal vs. Persistent Threads
- **Nanite Persistent Threads (Karis, SIGGRAPH 2021):** Single compute dispatch with a self-managed GPU ring queue; saves 10–60% on PC/console by eliminating barrier drains, *but* relies on forward-progress scheduling across active threadgroups—**undefined in D3D12/HLSL and prone to deadlocks on mobile TBDR GPUs**.
- **Aibou Decision (Multi-Pass BVH8 Baseline):** Build an 8-wide BVH over DAG groups (`BvhNode` with 8 child AABBs, 8 LOD spheres, 8 `child_counts` where `255` = internal BVH node and `< 255` = leaf cluster count, matching `bevyengine/bevy:crates/bevy_pbr/src/meshlet/asset.rs:58-70`).
  - Dispatch `cull_bvh` (`[numthreads(128,1,1)]`, 8 threads/node, 16 nodes/group) via `ExecuteIndirect` once per BVH depth level (`maxDepth` typically 4–6), ping-ponging a double-ended queue buffer (`bevyengine/bevy:crates/bevy_pbr/src/meshlet/cull_bvh.wesl:26-98`).
  - Optional **Persistent Threads fast path** can be enabled later strictly on verified desktop PC vendors (AMD/NVIDIA/Intel) via `RhiDeviceCapabilities`, disabled by default on tile-based GPUs.

### 2.2 Culling Pipeline & Two-Phase Hi-Z Occlusion
1. **Frustum Culling:** Extract 5/6 planes from `transpose(clipFromLocal)` and test local-space AABBs (`cull_shared.wesl:46-66`).
2. **Normal-Cone Backface Culling:** In `cull_clusters`, test Aibou's existing `MeshletCluster.ConeAxis`/`ConeCutoff` (`D:\gamedev\aibou\src\core\Aibou.Content\Assets\MeshletCluster.cs:19-20`):
   ```hlsl
   // Perspective cone cull (skip if double-sided or camera inside bounding sphere)
   float3 viewVec = normalize(clusterCenterLocal - cameraPosLocal);
   if (dot(viewVec, coneAxis) >= coneCutoff) return;
   ```
3. **Two-Phase Hi-Z Occlusion Culling** (Karis, SIGGRAPH 2021; `bevyengine/bevy:crates/bevy_pbr/src/meshlet/visibility_buffer_raster_node.rs:219-297`, `cull_shared.wesl:117-187`):
   - **Phase 1 (Main Pass):** Reproject AABB using `prevClipFromWorld * prevWorldFromLocal` and sample **previous frame's HZB** (4×4 min-depth tap at `mip = max(firstbithigh(maxSize) + 1, 2) - 2`, reversed-Z: occluded if `aabb.max.z <= hzbMinDepth`).
     - *Visible* clusters go to SW/HW raster queues -> rasterize into VisBuffer -> downsample current depth into **current frame's HZB**.
     - *Occluded* BVH nodes and clusters are appended to a **Phase 2 retest queue**.
   - **Phase 2 (Post Pass):** Test the Phase 2 queue against **current frame's HZB** using current transforms -> rasterize newly disoccluded clusters -> final HZB build for next frame.

---

## 3. Hybrid Rasterization & 64-Bit Visibility Buffer

### 3.1 64-Bit Visibility Buffer Layout & D3D12 SM 6.6 Compatibility
Pack each pixel as a 64-bit unsigned integer written via atomic maximum (reversed-Z: closer depth = larger `uint32`):
```text
Bit 63                             Bit 32 Bit 31                  Bit 7 Bit 6    Bit 0
+---------------------------------------+------------------------------+-------------+
|   asuint(ndcDepth)  [32 bits, Rev-Z]  |  visibleClusterIdx [25 bits] | triId [7 b] |
+---------------------------------------+------------------------------+-------------+
```
- **25-bit `visibleClusterIdx`** supports up to 33.5M visible clusters/frame; **7-bit `triId`** indexes `0..123` triangles per cluster.
- **CRITICAL D3D12 SM 6.6 Portability Rule:** Per Microsoft DirectX Specs (`HLSL_SM_6_6_Int64_and_Float_Atomics.md`), SM 6.6 **mandates** 64-bit integer atomics (`InterlockedMax`) on `RWByteAddressBuffer` / `RWStructuredBuffer` root descriptors (when `Int64ShaderOps` is true), whereas `RWTexture2D<uint64_t>` (`D3D12_FEATURE_D3D12_OPTIONS9::AtomicInt64OnTypedResourceSupported`) is **optional**.
  - **Extend `RhiDeviceCapabilities`** (`D:\gamedev\aibou\src\graphics\Aibou.Rhi\RhiDeviceCapabilities.cs:5-15`) with `SupportsAtomicInt64OnTypedResource` and `SupportsInt64ShaderOps`.
  - **Fast path:** `RWTexture2D<uint64_t>` with `InterlockedMax(visBuffer[px], packedVis)`.
  - **Universal SM 6.6 fallback:** `RWStructuredBuffer<uint64_t>` addressed via 8×8 Morton/swizzled tile index `((y >> 3) * tilesX + (x >> 3)) * 64 + morton8x8(x & 7, y & 7)` to preserve 2D cache locality without requiring typed 64-bit texture atomics.

### 3.2 Cluster Classification & Dual Rasterizers
In `cull_clusters`, project the cluster's AABB to screen space (`cull_clusters.wesl:65-95`):
- **Software Compute Rasterizer** (`screenAabbSize <= 64×64 px` AND does not cross near plane):
  - `[numthreads(128, 1, 1)]`, 1 cluster/workgroup (`visibility_buffer_software_raster.wesl:26-158`).
  - Threads `0..63` decode & project the ≤64 vertices into `groupshared float3 sVerts[64]`; `GroupMemoryBarrierWithGroupSync()`.
  - Threads `0..123` process 1 triangle each: backface cull (`edgeArea <= 0`), snap to 8-bit subpixel fixed-point with top-left fill rule (prevents cracks between adjacent triangles), clamp bbox to viewport.
  - Branch via `WaveActiveAnyTrue((maxX - minX) > 4)` between a tight bbox loop (for 1–4 px micro-triangles) and a scanline X-interval loop (for thin diagonal triangles).
- **Hardware Rasterizer** (`screenAabbSize > 64×64 px` OR near-plane intersecting):
  - **Tier 1 (`MeshShaderTier >= 1`):** `DispatchMeshIndirect` with `[numthreads(64, 1, 1)]` Mesh Shader outputting up to `64v / 124t` directly from the bindless cluster pool, writing to VisBuffer in the pixel shader via `InterlockedMax` (no color/depth ROP needed, dummy null-RTV viewport).
  - **Tier 0 Fallback (No Mesh Shaders):** `DrawInstancedIndirect` (`vertexCount = 124 * 3`, `instanceCount = hwClusterCount`), pulling cluster/vertex data via `SV_InstanceID` + `SV_VertexID` and emitting `NaN` for out-of-range triangles (`visibility_buffer_hardware_raster.wesl:29-78`), ensuring 100% compatibility on older GPUs.

---

## 4. Virtualized Geometry Page Streaming

### 4.1 `.aiboubin` v2 Paged Format (`128 KB` Fixed Pages)
Extend `AibouBinaryCodec` (`D:\gamedev\aibou\src\core\Aibou.Content\Serialization\AibouBinaryCodec.cs:11-12`, bumping `CurrentSchemaVersion` from `1` to `2` with asset type `MeshPaged = 2`):
- **Fixed 128 KB Pages:** Eliminates VRAM fragmentation in the resident pool. Because a cluster is ~1.5–2.5 KB and a group is 8–16 clusters, **split groups across contiguous page runs** (Nanite SIGGRAPH 2021) so average internal slack is `< 1%` (~1 KB/page).
- **Root Page (Always Resident):** Page 0 stores the top of the BVH8 hierarchy + coarsest DAG clusters, guaranteeing every mesh can render immediately without stalls or pop-in.
- **Per-Page Binary Layout (LZ4-compressed on disk):**
  1. `PageHeader` (cluster count, group-part count, vertex/index byte offsets, `FixupTableOffset`).
  2. `ClusterHeader[]` (quantization origin/bit-widths, `startVertexBit`, `startIndexByte`, `vertexCount`, `triCount`, normal cone, material ID).
  3. **Bitstream-packed quantized positions** (per-cluster local origin + variable bit-width relative to `1 / 2^q` cm grid, matching `bevyengine/bevy:crates/bevy_pbr/src/meshlet/asset.rs:75-100`).
  4. **Octahedral 2×16snorm normals** (`uint32`) + **FP16/UNORM16 UVs** + **8-bit local triangle indices** (`uint8[3 * triCount]`).
  5. **Fixup Table:** Lists parent BVH/cluster slots whose `residentPageIndex` must be patched when this page loads or evicts (a group is only enabled once *all* its sibling pages are resident).

### 4.2 GPU Feedback, Copy-Queue Residency Cache & LRU Eviction
1. **GPU Feedback Buffer:** During `cull_bvh`, whenever a node needs a child page (resident or unresident), emit `(meshId << 20) | pageIndex` and `priority = asuint(screenError)` into a fixed-size `RWByteAddressBuffer` hash-table/ring (deduplicated via `InterlockedMax` on priority).
2. **Async Readback & Dependency Resolution:** Read back the feedback buffer on CPU with a 2–3 frame fence delay (zero GPU stall). Expand requested pages to include all missing DAG ancestor pages and sibling group-part pages; sort by descending priority.
3. **Copy-Queue Upload & Fixup:**
   - Maintain a single large resident `DEFAULT` heap `ByteAddressBuffer` page pool (e.g., `256–512 MB`, 2048–4096 × 128 KB slots, tracked by `MemoryBudgetTracker`).
   - Stream LZ4-decompressed pages into Aibou's triple-buffered `UPLOAD` ring (bounded per-frame transfer budget, e.g., `8 MB/frame`), copy to resident pool slots via D3D12 **Copy Queue**, signal fence, and dispatch a tiny **GPU Fixup Compute Shader** on the Direct/Compute queue before `cull_bvh` to atomically patch BVH child residency bits.
4. **LRU Eviction:** Track `lastRequestedFrame` per resident slot. When the pool is full, evict lowest-priority, oldest-frame **leaf pages** first (never evict a page with resident children; never evict Root Page 0), running the uninstall fixup before reusing the slot.

---

## 5. Material & Animation Integration

### 5.1 VisBuffer Material Resolve & Analytic Derivatives (`ddx`/`ddy`)
1. **Material Classification & Depth Export:**
   - Run a lightweight full-screen pass (`resolve_depth_and_material`) that unpacks `visBuffer[px]` -> writes hardware depth (`SV_Depth`) for standard depth-tested passes (skybox, particles, transparents, skinned meshes) and emits a compact `R16_UINT` `MaterialSlotId` (or builds per-material 8×8 tile lists via compute).
2. **Bindless Material Resolve (ADR-0008 Integration):**
   - Dispatch per-material or uber-tile compute/fullscreen-quad passes referencing Aibou's global bindless descriptor heap (`BindlessIndex`).
   - Unpack `clusterId` and `triId` -> fetch 3 local vertices -> transform to world & clip space.
   - **Analytic Partial Derivatives (No Hardware Quad `ddx`/`ddy`):** Hardware `ddx`/`ddy` fails across triangle/cluster edges in a VisBuffer. Compute perspective-correct barycentrics $(\lambda_0, \lambda_1, \lambda_2)$ and analytic screen-space derivatives $\frac{\partial \lambda}{\partial x}, \frac{\partial \lambda}{\partial y}$ directly from the 3 clip-space vertices and `2.0 / viewportSize` (`bevyengine/bevy:crates/bevy_pbr/src/meshlet/visibility_buffer_resolve.wesl:36-80`, citing The-Forge `vb_shading_utilities.h.fsl`).
   - Interpolate `uv`, `ddx_uv`, `ddy_uv`, `worldNormal`, and derive surface-gradient `worldTangent` (`visibility_buffer_resolve.wesl:186-214`), then sample bindless textures using **`SampleGrad(sampler, uv, ddx_uv, ddy_uv)`**.
   - Write PBR attributes **plus** ADR-0008's `ShadingModelID` and NPR Feature/Skip Bitmask (`CHARACTER_MASK`, `SKIP_DEPTH_OUTLINE`, `SKIP_NORMAL_OUTLINE`, `SKIP_SSAO`, etc.) into Aibou's layer-separated transient RenderGraph buffers.
   - Compute temporal motion vectors by reprojecting the barycentric-interpolated vertex with `prevWorldFromLocal` (`visibility_buffer_resolve.wesl:146-152`).

### 5.2 Skinned / Morphed Meshes & NPR Outlines
- **Skinned & Morphed Meshes (`IDeformationProvider` / VRM Avatars):**
  - *Phase 1 (Immediate, Zero Risk):* Route skinned/morphed meshes through Aibou's existing GPU-skinned traditional/LOD0-meshlet pipeline, rendering directly into the resolved hardware depth + ADR-0008 GBuffer/Forward-MToon passes. This preserves exact blendshape/bone silhouettes, VRM spring bones, and prev/curr bone-palette motion vectors with zero DAG cracking.
  - *Phase 2 (Optional Cluster-DAG Skinning):* Cook deformable meshes with `simplify_regularize = true` (`zeux/meshoptimizer:demo/clusterlod.h:47-48`), inflate cluster AABBs conservatively by max bone displacement, cull clusters on GPU, and compute-skin *only visible clusters* into a transient `LinearArena`-backed GPU vertex buffer prior to HW/SW rasterization.
- **NPR Outlines (ADR-0008):**
  - *Environment Outlines:* Work out-of-the-box with zero extra geometry passes—the VisBuffer resolve pass outputs `Depth`, `WorldNormal`, and `SKIP_*_OUTLINE` feature bits directly into the ADR-0008 2×2 Laplacian edge pass (`D:\gamedev\aibou\docs\adr\ADR-0008-unified-pbr-and-npr-rendering.md:45-47`).
  - *Hero/Character Inverted-Hull Outlines:* Remain on the traditional/meshlet-LOD0 character pass (which has smooth averaged normals and vertex-color width control) and emit `CHARACTER_MASK` to suppress screen-space Laplacian outlines.

---

## Key C# / HLSL Struct Blueprint (Aibou Integration)

```csharp
// Aibou.Content.Assets (extends existing MeshletCluster)
[StructLayout(LayoutKind.Sequential)]
public struct VirtualMeshletDescriptor // 48 bytes
{
    public uint StartVertexPositionBit;
    public uint StartVertexAttributeId;
    public uint StartIndexByte;
    public byte VertexCountMinusOne;    // 0..63
    public byte TriangleCount;          // 1..124
    public byte BitsX, BitsY, BitsZ, QuantizationShift;
    public ushort MaterialSlot;
    public Vector3 QuantOrigin;
    public uint PackedNormalCone;       // 3x snorm8 axis + snorm8 cutoff
}

[StructLayout(LayoutKind.Sequential)]
public struct VirtualBvh8Node // 256 bytes (cache-line aligned)
{
    public unsafe fixed float AabbCenterAndError[8 * 4]; // xyz = center, w = parentError
    public unsafe fixed float AabbExtentAndChild[8 * 4]; // xyz = halfExtent, w = asfloat(childOffset)
    public unsafe fixed float LodSphere[8 * 4];          // xyz = center, w = radius
    public unsafe fixed byte ChildCounts[8];             // 255 = internal BVH node, else leaf cluster count
    public unsafe fixed byte ChildPageResidency[8];      // 0 = unresident (emit feedback), 1 = resident
}
```

---

## Primary Sources & Citations
1. **Brian Karis (Epic Games),** *"A Deep Dive into Nanite Virtualized Geometry"*, SIGGRAPH 2021 Advances in Real-Time Rendering in Games (cluster DAG, persistent threads, 64-bit `InterlockedMax` VisBuffer, two-phase HZB, 128 KB paged streaming & fixup tables, VisBuffer material resolve).
2. **Bevy Engine (`bevyengine/bevy`):**
   - Offline DAG & METIS grouping: `bevyengine/bevy:crates/bevy_pbr/src/meshlet/from_mesh.rs:24-240,295-430`
   - BVH8 & Meshlet data layout: `bevyengine/bevy:crates/bevy_pbr/src/meshlet/asset.rs:58-136`
   - Multi-pass BVH8 & cluster culling: `bevyengine/bevy:crates/bevy_pbr/src/meshlet/cull_bvh.wesl:26-98`, `cull_clusters.wesl:27-98`, `cull_shared.wesl:13-187`
   - Hybrid SW/HW VisBuffer rasterizers: `bevyengine/bevy:crates/bevy_pbr/src/meshlet/visibility_buffer_software_raster.wesl:26-158`, `visibility_buffer_hardware_raster.wesl:29-78`
   - Two-phase HZB orchestration: `bevyengine/bevy:crates/bevy_pbr/src/meshlet/visibility_buffer_raster_node.rs:219-297`
   - Analytic `ddx`/`ddy` VisBuffer resolve: `bevyengine/bevy:crates/bevy_pbr/src/meshlet/visibility_buffer_resolve.wesl:36-214`
3. **Arseny Kapoulkine (`zeux/meshoptimizer`):**
   - Cluster-LOD DAG builder, monotonic bounds, boundary locking, regularization, and hierarchy builder: `zeux/meshoptimizer:demo/clusterlod.h:16-143,459-495,703-920`
4. **Microsoft DirectX Specs:** *HLSL Shader Model 6.6 Atomic Operations* (`HLSL_SM_6_6_Int64_and_Float_Atomics.md` — mandatory `RWByteAddressBuffer`/`RWStructuredBuffer` 64-bit atomics vs. optional `AtomicInt64OnTypedResourceSupported`).
5. **Aibou Codebase:** `D:\gamedev\aibou\docs\adr\ADR-0008-unified-pbr-and-npr-rendering.md:1-60`, `D:\gamedev\aibou\src\core\Aibou.Content\Serialization\AibouBinaryCodec.cs:11-50`, `D:\gamedev\aibou\src\core\Aibou.Content\Assets\MeshletCluster.cs:10-22`, `D:\gamedev\aibou\src\graphics\Aibou.Rhi\RhiDeviceCapabilities.cs:5-15`.
