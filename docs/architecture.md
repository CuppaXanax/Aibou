# Aibou Engine Architecture

## Overview

Aibou is a managed-first game engine written in C# for .NET 11 (`net11.0`). Engine assemblies are trimming- and Native AOT-compatible, and every subsystem is composed explicitly at startup through `AibouHostBuilder`. The engine is organized as a set of layered assemblies: lower layers define contracts and data, and higher layers consume them without reverse dependencies.

This article describes the assembly layering, the invariants that keep the layers independent, the memory model, and the hosting and job-execution model. For the per-frame sequence, see [Engine & Frame Lifecycle](frame-lifecycle.md). For the status of individual features, see the [Capability Matrix](capability-matrix.md).

## Assembly layering

The following diagram shows the principal runtime assemblies listed in `Aibou.slnx`. Arrows point from a consumer to the assembly it depends on. Tools, tests, samples, and several satellite assemblies (for example, `Aibou.Drawing.*`, `Aibou.Networking.*`, and `Aibou.Levels.*`) are omitted for clarity.

```
 Applications: games, demos, samples (public API only)
        |
        v
+------------------------------------------------------------------------+
| Application layer                                                      |
|   Aibou.GameApplication   Aibou.Runtime   Aibou.Extensions.Hosting     |
+------------------------------------------------------------------------+
        |
        v
+--------------------------------+   +-----------------------------------+
| Opt-in rendering satellites    |   | World & simulation                |
|   Aibou.Rendering.Outdoors     |   |   Aibou.World  Aibou.Physics      |
|   Aibou.Rendering.Sprites      |   |   Aibou.Navigation  Aibou.Levels  |
|   Aibou.Rendering.VirtualGeom. |   |   Plugins: Aibou.Plugin.Jolt,     |
|   Aibou.Rendering.PathTracing  |   |   .Box2D, .DotRecast              |
|   Aibou.VFX                    |   +-----------------------------------+
+--------------------------------+
        |
        v
+--------------------------------+   +-----------------------------------+
| Aibou.Rendering                |   | Production                        |
|   RendererSubsystem,           |   |   Aibou.Media  Aibou.Cinematics   |
|   RenderGraph, IRenderPass,    |   |   Aibou.Compositing               |
|   IRendererFeature             |   +-----------------------------------+
+--------------------------------+
        |               |
        v               v
+----------------+  +------------------+  +-------------------------------+
| Aibou.RHI      |  | Aibou.Shaders    |  | Aibou.Content  Aibou.Animation|
|  (contracts)   |  |  (C# shader DSL, |  | Aibou.Platform  Aibou.Audio   |
+----------------+  |   codec)         |  +-------------------------------+
   ^    ^    ^      +------------------+
   |    |    |  implemented by
   |    |    +-- Aibou.RHI.WebGpu   (browser WebGPU, WGSL)
   |    +------- Aibou.RHI.Vulkan   (Vulkan, HLSL -> SPIR-V via DXC)
   +------------ Aibou.RHI.D3D12    (Direct3D 12, HLSL -> DXIL via DXC)
        |
        v
+------------------------------------------------------------------------+
| Aibou.Core: hosting and DI, frame pipeline, arenas and pools, budgets, |
| jobs, telemetry, math, and shared deformation contracts                |
+------------------------------------------------------------------------+
```

Platform backends (`Aibou.Platform.Windows`, `Aibou.Platform.Linux`, `Aibou.Platform.Web`) implement `Aibou.Platform` contracts. Audio backends (`Aibou.Audio.XAudio2`, `Aibou.Audio.Sdl3`, `Aibou.Audio.WebAudio`) implement `Aibou.Audio` contracts. An application selects exactly one backend of each kind at startup.

### Rendering features

`Aibou.Rendering` contains the renderer core: the render graph, built-in passes, materials, lighting, and post-processing. Optional rendering capabilities live in satellite assemblies so that applications reference and pay for only the features they use.

| Assembly | Provides | Registration |
|---|---|---|
| `Aibou.Rendering.Sprites` | Sprite batching and sprite passes. | `RendererOptions.AddSprites` |
| `Aibou.Rendering.VirtualGeometry` | Cluster-based virtual geometry passes. | `RendererOptions.AddVirtualGeometry` |
| `Aibou.Rendering.PathTracing` | Progressive CPU and GPU path tracing, reference film, and baking. | `RendererOptions.AddPathTracing` |
| `Aibou.Rendering.Outdoors` | Landscape, water, outdoor decals and foliage, and tile-scoped PCG (`Aibou.Rendering.Outdoors.PCG`). | Library types consumed by the application; no renderer feature. |
| `Aibou.VFX` | GPU and CPU particle effects, ribbons, mesh particles, and visual fluids. | `RendererOptions.UseVFX` with a `VFXRenderPass` |

`Aibou.Rendering.Sprites`, `Aibou.Rendering.VirtualGeometry`, and `Aibou.Rendering.PathTracing` participate in rendering by implementing `IRendererFeature`; their registration methods call `RendererOptions.AddFeature`. `Aibou.VFX` instead inserts its pass into the default 3D pass recipe, after transparent lighting and before HDR post-processing. The renderer calls each feature to contribute passes, to prepare per-frame data before rendering, and to contribute shader compile requests; the same requests are returned by `RendererBuiltInShaderRequests.ForRenderer` for offline precompilation, so feature shaders are compiled only when the feature is registered. The renderer disposes registered features when it shuts down.

### Shaders

Shaders are authored in C# with `[AibouShader]` and `[ShaderModule]`. `Aibou.Shaders.Generator` emits HLSL and WGSL at build time. Generated sources are stored in the assembly as Deflate-compressed UTF-8 data and decoded lazily, on first use, by `GeneratedShaderSourceCodec`. Each RHI host extension registers its compiler: `UseD3D12RHI` supplies `DxcShaderCompiler`, `UseVulkanRHI` supplies a DXC-based SPIR-V compiler, and `UseWebGpuRHI` supplies `PrecompiledWgslShaderCompiler`, which validates and UTF-8-encodes WGSL without resolving rendering assets. The rendering layer passes the source appropriate to the active backend in `ShaderCompileRequest.Source`. Shader graphs allocate texture parameters from a single eight-slot metadata table and walk a typed DAG before emitting HLSL and WGSL separately.

### Physics

`Aibou.Physics` defines backend-neutral physics contracts on top of `Aibou.World`. Backends are plugins. `Aibou.Plugin.Jolt` binds to a native library that is built entirely from source against `jrouwe/JoltPhysics` `v5.3.0` by `scripts/build-aibou-jolt.ps1`. The script produces `aibou_jolt.dll` on Windows, `libaibou_jolt.so` on Linux, and the static library `aibou_jolt.a` (with `libJolt.a`), which is linked into `browser-wasm` builds. `Aibou.Plugin.Box2D` provides 2D physics.

## Layering invariants

1. **No circular dependencies.** `Aibou.Core` has no dependency on rendering, content, animation, or platform assemblies.
2. **Backend isolation.** `Aibou.Rendering` depends only on `Aibou.RHI` contracts and never on `Aibou.RHI.D3D12`, `Aibou.RHI.Vulkan`, or `Aibou.RHI.WebGpu`. The backend is selected by registering an `IRHIDevice` implementation at host startup.
3. **Animation independence.** `Aibou.Animation` has no dependency on `Aibou.Rendering` or `Aibou.RHI`. Rendering consumes evaluated bone palettes and morph weights exclusively through `IDeformationProvider` and `DeformationFrameData`, which carry both current and previous poses for temporal motion vectors.
4. **Source-to-runtime separation.** `Aibou.Content` isolates importers (glTF 2.0, VRM 1.0, PMX) from runtime representations (`AibouMesh`, `AibouMaterial`, `AibouSkeleton`, `AibouAnimationClip`). Runtime formats are binary-serializable (`.aiboubin`) and support offline cooking.
5. **Opt-in features.** Optional rendering capabilities are separate assemblies registered through `IRendererFeature` or explicit render passes. The renderer core does not reference them.
6. **Unopinionated core.** The core imposes no mandatory ECS, scene graph, or editor. Gameplay layers such as `Aibou.World` and `Aibou.Runtime` compose on top of `Aibou.Core` and remain optional.

### Remarks

- **Morph streams.** Use `IAnimationSystem.CreateMorphStream(pose, morphTargetCount)` for each primitive that has its own morph indices. Assign the returned handle to the render instance and set its morph overrides before animation ticks. Streams occupy instance slots, share the parent's bone history and GPU palette, and keep independent current and previous weights. They do not inherit clip morph channels. Destroying the pose releases all its streams.
- **Material parameters.** Material assets carry render state separately from case-insensitive `Scalars`, `Vectors` (`Vector4`), and `Textures` (`AssetHandle<AibouTexture>`) bags. Use `MaterialParameterNames` for built-in parameter names and `SetScalar`, `SetVector`, or `SetTexture` for custom names. Version-one `.aiboumat.json` files accept named `scalars`, four-component `vectors`, and named URI entries in `textures`; existing `params` and `custom` fields remain supported. Parameters are packed into GPU constants at material-instance creation, so rendering performs no per-frame asset-bag lookups.
## ECS queries and access declarations

`EntityWorld.Join<T1, T2>(JoinIterationOrder)` and its three-component overload return typed, allocation-free iterators. Choose `Deterministic` for ascending entity-slot order, independent of dense-table swap-and-pop history, or `Dense` to drive iteration from the smallest required component table's current dense order. Structural changes to any required, optional, or excluded table during enumeration fail fast with `InvalidOperationException`; replacing an existing component value does not invalidate the iterator. Up to two `WithOptional<T>()` filters make additional components available through `HasOptional<T>()` and `GetOptionalReadOnly<T>()`; optional components do not filter out entities that lack them. Up to two `Without<T>()` filters exclude entities carrying those components. Use the `ReadFirst`/`ReadSecond`/`ReadThird` row properties for read-only access and the corresponding writable properties only when the system declares writes.

Systems should declare all component, transform and shared service tokens through `IWorldSystem.Access`. Descriptors are frozen at registration. ECS tables, joins, and transform APIs check accesses on use, including helper methods and child ranges reached from `Execute`; retrieving a mutable span or reference requires a write declaration because later accesses through that alias cannot be observed. Mutable transform-column spans retain full legacy hierarchy propagation for correctness; prefer slot ref accessors (which mark the branch dirty) or call `MarkDirty(slot)` after writing through a retained alias to use the dirty-subtree path. `AIBOU081` statically checks direct component-table operations when a simple access declaration is visible, including `GetRef` as a write and partial systems declared across files. Runtime checks remain necessary for indirect access.

Structural changes require exclusive mutation-lane ownership, not a permanent thread ID. From a declared system, use `EnqueueCommand` for spawning or changing table structure. Signals, commands and deferred despawns merge in registration order, then by range start and local emission sequence. Keep OS events, JS interop and RHI submission on the host thread.

Both 2D and 3D transform propagation use preallocated breadth-by-depth work storage and recompute only dirty subtrees. When an initialized world has a worker-backed `JobScheduler`, wide depth frontiers dispatch through `DispatchParallelFor`; narrow frontiers and missing/zero-worker schedulers use the serial path. Each depth completes before its children run, and unrelated subtrees are not descended. A partial 3D `PropagateWorldMatricesRange` preserves dirty state on nodes with children so a later full propagation still updates their subtrees. Marking a transform dirty is safe for concurrent calls on disjoint entities (including branches with shared ancestors); run propagation at a synchronization boundary after those writes complete.

## Memory domains and static provisioning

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


## Hosting and frame lifecycle

The host follows the ASP.NET Core composition model. Services, subsystems, render passes, and frame middleware are registered on `AibouHostBuilder`, and the builder is frozen by `Build()`:

```csharp
IAibouHost host = AibouHostBuilder.Create()
    .UseWindowsPlatform()
    .UseD3D12RHI(options => options.EnableDebugLayer = true)
    .AddContentSystem(options => options.CacheBudgetBytes = 512L * 1024 * 1024)
    .AddAnimationSystem()
    .AddRenderer(options => options.Strategy = RenderStrategy.Deferred)
    .AddRenderPass(services => new MyCustomPostPass())
    .UseFrameMiddleware(services => new MyFrameMiddleware())
    .Build();
```

- **Cold path (startup).** Service registration, capability negotiation, subsystem construction and initialization, and pipeline compilation.
- **Hot path (per frame).** Pre-sorted subsystem arrays and a compiled middleware delegate run without dictionary lookups, reflection, or managed allocations.

For the complete startup, frame, and shutdown sequence, see [Engine & Frame Lifecycle](frame-lifecycle.md).
## Persistent jobs and compiled dependencies

`JobScheduler` owns persistent workers and supports both synchronous `DispatchParallelFor` and reusable compiled DAGs. Build a `JobGraph` once with callbacks bound to system instances, then `Execute` it repeatedly. `JobNodeHandle` edges express fan-out and fan-in; ready nodes are queued as soon as their own predecessors finish rather than waiting at a per-wave barrier. The returned `JobHandle` is a graph completion fence; `Complete` joins synchronously and propagates faults or cancellation. A graph may have only one execution in flight, and its earlier fence becomes stale when the graph is reused.

The joining caller helps only the target frame graph. Each parallel range batch owns its own cursor and fence, including batches started by graph nodes. `JobPriority.Background` uses at most `max(1, WorkerCount - 2)` workers. With zero workers, call `PumpBackground(budget)` between frames until `IsCompleted` before joining background work. A budget bounds admission, not individual callback duration; split long work into short dependent nodes.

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

## See also

- [Engine & Frame Lifecycle](frame-lifecycle.md)
- [Capability Matrix](capability-matrix.md)
- [Roadmap](roadmap.md)
- [Public naming conventions](naming-conventions.md)
- [ADR-0001: Managed-first hosting and memory](adr/ADR-0001-managed-first-hosting-and-memory.md)
- [ADR-0009: Layered opt-in composition](adr/ADR-0009-layered-opt-in-composition.md)
