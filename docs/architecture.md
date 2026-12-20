# Aibou Engine Architecture

Aibou is a general-purpose, managed-first game engine written in modern C# and .NET 10. It combines Unreal-class systems architecture, XNA-like developer ergonomics, ASP.NET Core-inspired composability, and a COM-inspired binary ABI for native consumption via Native AOT.

## Subsystem Dependency Graph

```
                    +------------------------------------+
                    |     Aibou.Samples.ReferenceApp     |  (Managed C# consumer, public API only)
                    +-----------------+------------------+
                                      |
          +---------------------------+---------------------------+
          |                           |                           |
          v                           v                           v
+-------------------+       +-------------------+       +-------------------+
|  Aibou.Rendering  |       |   Aibou.Content   |       |  Aibou.Animation  |
|  (Render Graph,   |       |  (Assets, Handles,|       |  (Skeletons, Clips|
|   PBR/MToon,      |       |   Async Streaming,|       |   Blending, Morphs|
|   LOD, PostFX)    |       |   glTF/VRM Import)|       |   Pose Contracts) |
+----+----+---------+       +---------+---------+       +---------+---------+
     |    |                           |                           |
     |    | (consumes IDeformationProvider / PoseSnapshot)        |
     |    +---------------------------+---------------------------+
     |                                |
     v                                |
+-------------------+                 |
|     Aibou.Rhi     |                 |
| (Device, Queues,  |                 |
|  Bindless, Shaders|                 |
|  RT/Meshlet ABI)  |                 |
+---------+---------+                 |
          ^                           |
          | (implements)              |
+---------+---------+                 |
|  Aibou.Rhi.D3D12  |                 |
| (Direct3D 12 +    |                 |
|  DXC Backend)     |                 |
+---------+---------+                 |
          |                           |
          +-------------+-------------+
                        |
                        v
            +-----------------------+
            |      Aibou.Core       |
            | (Hosting/DI, Arenas,  |
            |  Pools, Fixed Queues, |
            |  Budgets, Telemetry)  |
            +-----------+-----------+
                        |
                        v
            +-----------------------+
            |  Aibou.Abstractions   |
            | (Cross-subsystem      |
            |  contracts & spatial  |
            |  primitives)          |
            +-----------------------+

Native Consumption Path (Same Engine Implementation):

+-------------------+     +-------------------+
|   Rust Consumer   |     |   C++ Consumer    |
|  (RAII Wrapper)   |     |  (ComPtr Wrapper) |
+---------+---------+     +---------+---------+
          |                         |
          +------------+------------+
                       | C ABI (aibou_abi.h: IAibouUnknown / vtables)
                       v
            +-----------------------+
            |  Aibou.Interop.Native |  (Native AOT DLL: Aibou.Native.dll)
            |  (COM-style VTables,  |  --> wraps exact same AibouHost,
            |   UnmanagedCallersOnly|      ContentManager, Animation, Renderer)
            +-----------------------+
```

## Layering Invariants

1. **Zero circular dependencies.** `Aibou.Core` has no dependencies on rendering, content, or animation.
2. **Backend isolation.** `Aibou.Rendering` depends only on `Aibou.Rhi` contracts, never on `Aibou.Rhi.D3D12`. Replacing D3D12 with Vulkan requires registering a different `IRhiDevice` implementation at host startup.

3. **Animation independence.** `Aibou.Animation` has zero dependency on `Aibou.Rendering` or `Aibou.Rhi`. Rendering consumes evaluated bone palettes and morph weights exclusively through `IDeformationProvider` and `DeformationFrameData` (containing both current and previous frame poses for temporal motion vectors).
   Use `IAnimationSystem.CreateMorphStream(pose, morphTargetCount)` for each primitive with its own morph indices. Assign the returned handle to the render instance and set its morph overrides before animation ticks. Streams occupy instance slots, share the parent's bone history and GPU palette, and keep independent current and previous weights. They do not inherit clip morph channels. Destroying the pose releases all its streams.
4. **Source-to-runtime separation.** `Aibou.Content` isolates importers (`glTF 2.0`, `VRM 1.0`) from runtime representations (`AibouMesh`, `AibouMaterial`, `AibouSkeleton`, `AibouAnimationClip`). Runtime formats are binary-serializable (`.aiboubin`) and support offline cooking.

Material assets carry render state separately from case-insensitive `Scalars`, `Vectors` (`Vector4`), and `Textures` (`AssetHandle<AibouTexture>`) bags. Use `MaterialParameterNames` for built-in parameter names and `SetScalar`, `SetVector`, or `SetTexture` for custom names. Version-one `.aiboumat.json` files accept named `scalars` and four-component `vectors`, plus named URI entries in `textures`; existing `params` and `custom` fields remain supported. At material-instance creation, parameters are packed into GPU constants and texture handles are cached for rendering without per-frame asset-bag lookups. Binary materials use the version-one `.aiboubin` schema.
5. **Unopinionated core, composable gameplay layers.** The core engine imposes no mandatory ECS, scene graph, node hierarchy, or editor; composable gameplay systems layer cleanly on top of `Aibou.Abstractions` and `Aibou.Core` in subsequent milestones.
6. **Single engine implementation.** `Aibou.Interop.Native` compiles the exact same managed engine assemblies with Native AOT into a shared library exposing COM-inspired vtables.

Shader compilers are registered by their backend host extensions: `UseD3D12Rhi` supplies `DxcShaderCompiler`, and `UseWebGpuRhi` supplies `PrecompiledWgslShaderCompiler`. The rendering layer selects and passes the appropriate source in `ShaderCompileRequest.Source`; the WebGPU compiler only validates and UTF-8-encodes WGSL and does not resolve rendering assets. Shader graphs allocate texture parameters from a single eight-slot metadata table and walk a typed DAG before emitting HLSL and WGSL separately.

## ECS queries and access declarations

`EntityWorld.Join<T1, T2>(JoinIterationOrder)` and its three-component overload return typed, allocation-free iterators. Choose `Deterministic` for ascending entity-slot order, independent of dense-table swap-and-pop history, or `Dense` to drive iteration from the smallest required component table's current dense order. Structural changes to any required, optional, or excluded table during enumeration fail fast with `InvalidOperationException`; replacing an existing component value does not invalidate the iterator. Up to two `WithOptional<T>()` filters make additional components available through `HasOptional<T>()` and `GetOptionalReadOnly<T>()`; optional components do not filter out entities that lack them. Up to two `Without<T>()` filters exclude entities carrying those components. Use the `ReadFirst`/`ReadSecond`/`ReadThird` row properties for read-only access and the corresponding writable properties only when the system declares writes.

Systems should declare all component and transform tokens through `IWorldSystem.Access`. Descriptors are frozen at registration. In Debug/development builds, ECS tables, joins, and transform APIs check accesses on use, including helper methods reached from `Execute`; retrieving a mutable span or reference requires a write declaration because later accesses through that alias cannot be observed. Mutable transform-column spans retain full legacy hierarchy propagation for correctness; prefer slot ref accessors (which mark the branch dirty) or call `MarkDirty(slot)` after writing through a retained alias to use the dirty-subtree path. `AIBOU081` statically checks direct component-table operations when a simple access declaration is visible, including `GetRef` as a write and partial systems declared across files. Runtime checks remain necessary for indirect access.

Both 2D and 3D transform propagation use preallocated breadth-by-depth work storage and recompute only dirty subtrees. When an initialized world has a worker-backed `JobScheduler`, wide depth frontiers dispatch through `DispatchParallelFor`; narrow frontiers and missing/zero-worker schedulers use the serial path. Each depth completes before its children run, and unrelated subtrees are not descended. A partial 3D `PropagateWorldMatricesRange` preserves dirty state on nodes with children so a later full propagation still updates their subtrees. Marking a transform dirty is safe for concurrent calls on disjoint entities (including branches with shared ancestors); run propagation at a synchronization boundary after those writes complete.

## Memory Domains & Static Provisioning

Aibou partitions memory into explicit, budgeted domains tracked by `MemoryBudgetTracker`:

| Domain | Backing Store | Lifecycle | Steady-State GC Impact |
|---|---|---|---|
| **Managed Transient** | Gameplay/app heap | Standard .NET GC | Engine allocates **0 bytes/frame** in steady state; gameplay is free to write idiomatic C#. |
| **Render Graph Frame Tables** | Reusable managed arrays and fixed barrier scratch | Reset once per frame | Tables grow on demand; no allocations at warmed capacity. |
| **Unmanaged Frame Arena** | `NativeMemory.AlignedAlloc` (`LinearArena`) | Reset once per frame | Zero GC pressure; used for draw packets and bone palettes. |
| **Unmanaged Persistent Pool** | `UnmanagedPool<T>` (generational handles) | Explicit create/destroy | Fixed-capacity contiguous storage for GPU resource descriptors, mesh headers, and animation instances. |
| **GPU Upload Ring** | Mapped D3D12 `UPLOAD` heap | Triple-buffered per frame | Bounded ring buffer with fence retirement; dynamic uploads respect explicit frame transfer budgets. |
| **GPU Resident** | D3D12 `DEFAULT` heap | Explicit residency & eviction | Budgeted VRAM pools for meshes, textures, acceleration structures, and transient render graph targets. |

GPU hard limits are enforced before backend allocation. D3D12 charges committed allocation-info sizes through fence retirement; Vulkan charges backing `VkDeviceMemory` blocks once, not every resource sharing a block. WebGPU lacks physical allocation queries and therefore reports conservative logical estimates instead of physical VRAM usage.

## Hosting & Frame Lifecycle

Inspired by ASP.NET Core:

```csharp
var host = AibouHost.CreateBuilder()
    .UseD3D12Rhi(options => { options.EnableValidation = true; })
    .AddContentSystem(options => { options.MemoryBudgetBytes = 512 * 1024 * 1024; })
    .AddAnimationSystem()
    .AddRenderer(options => { options.Strategy = RenderStrategy.ForwardPlus; })
    .AddContentProvider<MyCustomContentProvider>()
    .AddRenderPass<MyCustomPostPass>()
    .UseFrameMiddleware<FrameProfilerMiddleware>()
    .Build();
```

- **Cold path (startup):** Service registration, capability negotiation, subsystem initialization, and pipeline compilation.
- **Hot path (per-frame):** Pre-resolved subsystem arrays and compiled middleware delegates execute with zero dictionary lookups, zero reflection, and zero managed allocations.

## Persistent Jobs and Compiled Dependencies

`JobScheduler` owns persistent workers and supports both synchronous `DispatchParallelFor` and reusable compiled DAGs. Build a `JobGraph` once with callbacks bound to system instances, then `Execute` it repeatedly. `JobNodeHandle` edges express fan-out and fan-in; ready nodes are queued as soon as their own predecessors finish rather than waiting at a per-wave barrier. The returned `JobHandle` is a graph completion fence; `Complete` joins synchronously and propagates faults or cancellation. A graph may have only one execution in flight, and its earlier fence becomes stale when the graph is reused.

```csharp
var graphBuilder = new JobGraphBuilder();
JobNodeHandle poll = graphBuilder.Add(pollSystem.Update);
JobNodeHandle simulate = graphBuilder.Add(simulationSystem.Update, poll);
JobNodeHandle animate = graphBuilder.Add(animationSystem.Update, poll);
graphBuilder.Add(postUpdateSystem.Update, simulate, animate);
JobGraph graph = graphBuilder.Compile();

// Keep `graph` and `scheduler` for the lifetime of the systems; this reuses
// the compiled nodes, edges, queue storage, and worker pool each frame.
JobHandle fence = scheduler.Execute(graph);
if (scheduler.IsCompleted(fence))
{
    // Work is finished; this check does not propagate failures.
}
scheduler.Complete(fence);
```

Systems not declared in the DAG are caller-owned barriers: join the current
fence, invoke each such system on the caller, then submit the next compiled
segment. Check `IsExecutingOnCurrentThread` before submitting work from a
callback when a synchronous join would be required. Cancellation stops
queued and not-yet-ready nodes; already-running
callbacks finish before the fence settles. A callback fault prevents its
dependents from running while independent nodes already in progress are
allowed to finish. Reusing the same graph concurrently or joining from one of
its own scheduler callbacks is rejected rather than risking corruption or
worker starvation.

`EntityWorld` compiles each tick phase when registration changes. A reader
depends on the component's last writer; a writer depends on the previous
writer and every intervening reader. Disjoint systems may overlap even when
another chain advances. Use an explicit access token for shared resources
outside component storage. An undeclared system (`Access == null`) joins all
earlier work and runs on the caller before later work starts. The phase joins
before control returns to the caller. With no workers, or inside a callback on
the same scheduler, the world runs in registration order without submitting a
nested graph. `SystemWavePlanner.BuildWaves` remains available for callers
that explicitly need batches, not as the world's execution strategy.
