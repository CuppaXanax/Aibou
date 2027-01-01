# Diagnostics and profiling

Aibou exposes diagnostics through .NET `Meter`, `ActivitySource`, and `EventSource` APIs. Instrumentation is opt-in at collection time: without a `MeterListener`, `ActivityListener`, or EventPipe consumer, the hot-path diagnostics checks do not allocate. The bounded `FrameProfiler` and `PerfettoTraceRecorder` can also be used directly by tools or tests.

To inspect a running game's entities and state, or get its errors as JSON, see
[Drive a running game](live-session.md).

## Source analyzer checks

`AIBOU081` flags direct component-table reads or writes missing from a simple `IWorldSystem.Access` declaration. The ECS access guard also verifies runtime touches, including indirect calls. Prefer declaring access rather than suppressing these checks.

`AIBOU087` rejects asynchronous suspension and blocking operations in `IWorldSystem.Execute`, including nested lambdas and reachable same-type methods. Move long-lived work to an owner-scoped frame script. `AIBOU088` identifies mutation paths that have crossed an external await. Await `world.Frames.NextAsync()` or `NextFixedUpdateAsync()` and validate the target lifetime before writing. See [ADR-0016](adr/ADR-0016-frame-aware-async.md).

`AIBOU082` flags reads of a generated shader's `Hlsl` or `Wgsl` constant outside the rendering and backend layers. Pass the generated program or entry to the renderer instead. This check applies to game code even where the identifier naming rule (`AIBOU004`) is disabled to allow backend setup.
`AIBOU083` rejects game-side selection or inspection of backend-specific shader artifacts; use the generated program reference and let the renderer select the packaged artifact. `AIBOU084` rejects duplicate physical binding declarations in game code, including explicit register/space assignments; declare logical bindings once in the shader contract. `AIBOU085` rejects constructing permutation keys or directly invoking variant compilation/planning APIs outside engine and test assemblies; declare the finite legal choices in shader contracts. `AIBOU086` rejects source compiler registration when the SDK builds a packaged game (`AIBOU_PACKAGED`); packaged execution must resolve the cooked shader archive without a compiler fallback. Explicit low-level RHI/compiler tests remain supported.

The shader generator reports invalid identities (`AIBOU090`) and duplicate identities (`AIBOU091`). Keep the declared shader and surface identities stable when renaming the C# type. `AIBOU092` reports invalid compositions and surface-hook declarations. A surface may combine any subset of `[SurfaceEvaluator]`, `[VertexModifier]`, `[CoverageEvaluator]`, and `[LightEvaluator]`, but must use exactly one Standard surface and no shader entries, programs, templates, pass overrides, bindings, advanced feature requirements, or stage-only inputs. Providers must be static, non-generic, and use the exact names and signatures documented in [jam.md](jam.md#standard-vertex-and-coverage-hooks) and [the PBR light evaluator section](jam.md#standard-pbr-light-evaluator). A vertex modifier must declare a finite, positive conservative `maxDisplacement`; it bounds the object-space offset returned by `Displace`, not the final vertex position. `[LightEvaluator]` requires `Float3 EvaluateLight(Float3 baseColor, Float3 normal, Float3 viewDir, Float3 lightDir, float roughness)` and supplies only standard PBR direct light; HLSL/WGSL artifacts are supported. The renderer applies radiance, attenuation, and visibility outside the callback. It does not replace custom graph lighting, MToon, Unlit, or indirect lighting. Follow jam.md's coordinate and unit conventions: `SampleCustom0` uses linear-wrap sampling and returns white when unbound; `Custom0` through `Custom3` are per-object Float4 rows. Per-instance edits use `RenderScene.SetMaterialCustomScalar`, `SetMaterialCustomVector`, or `ClearMaterialCustomOverride`. `AIBOU093` reports ambiguous compositions, including duplicate evaluator, modifier, coverage, or light providers; keep at most one of each. Displacement and coverage are unsupported on `MeshletForward`; a light-evaluator surface must omit that pass, and an explicit unsupported pass request fails planning/cooking rather than silently falling back. `AIBOU092` checks provider signatures and composition, not semantic unit correctness. For `AIBOU094`, match the pixel shader's inputs to the vertex shader's outputs, including semantics, types and interpolation.

### Material surface diagnostics

In development tooling, inspect a surface's diagnostic snapshot rather than
guessing which standard family or shader variant was selected. It identifies
the stable contract and surface IDs and name; selected family and why it was
chosen; the declared surface providers, bindings, parameter names/defaults,
and layout version; cached variants and a selected key when one is unique;
and unsupported paths with a reason for each. This makes the distinction visible
between a missing/unsupported pass and a deliberate standard-family choice.
The renderer helper returns a `ShaderSurfaceDiagnosticsSnapshot`:

```csharp
using Aibou.Rendering.Shaders;

// renderer is the active RendererSubsystem.
var surfaceTemplate = renderer.Materials!.RegisterSurface(
    WeatheredSurface.Surface,
    WeatheredSurface.CreateModule());
var snapshot = ShaderSurfaceDiagnostics.Create(
    surfaceTemplate.Shader,
    renderer.ShaderLibrary!.Pipelines);
```

Its signature is `Create(ShaderAsset asset, PipelineVariantCache pipelineCache,
ShaderVariantPlan? plan = null, MaterialInstance? materialInstance = null)`.
The optional plan supplies unsupported-path rejections. A supplied material
instance must use the same registered surface; it contributes live row values
and binding state.

The snapshot includes `SurfaceReference`, `ContractAssetId`, `SurfaceId`,
`SurfaceName`, `Family`, `FamilySelectionReason`, `Providers`, `Bindings`,
`RendererBindings`, `LayoutVersion`, `Parameters`, `RuntimeParameters`,
`SelectedVariant`, `VariantSelectionReason`, `UnsupportedPaths`, and
`CachedVariants`. `Parameters` describes declared names, rows, shapes, and
defaults; `RuntimeParameters` reports each live value's name, row, shape, and
X/Y/Z/W when a material instance is supplied, and is empty otherwise.
`CachedVariants` lists actual cached pipeline keys and their reasons.
`SelectedVariant` is populated only when exactly one variant is cached; it is
null when none or multiple variants are cached, with `VariantSelectionReason`
explaining the state. Without a plan, `UnsupportedPaths` is empty.

`Bindings` contains resource declarations authored in the generated surface
contract. `RendererBindings` is a separate list of renderer-managed resources
used by surface helpers; for `SampleCustom0`, it reports the renderer-owned
texture and sampler, including runtime binding slot/bound state where
available. Neither list enumerates every renderer-owned resource inherited
from a pass family, such as frame/object/material data and standard lighting
inputs. Evaluator-only Standard surfaces cannot declare their own bindings;
access standard material resources through documented surface helpers rather
than assigning physical slots. For pass overrides that declare resources,
`Bindings` describes those authored declarations.

To inspect pipelines already resident in the cache for that surface, use:

```csharp
var variants = renderer.ShaderLibrary!.Pipelines.GetCachedSurfaceVariants(surfaceTemplate.Shader);
```

Each record contains a `PipelineVariantKey` and `SelectionReason`, including
the pass, normalized feature flags, shading model, render-target layout,
surface parameter-layout version, and render state. This is a snapshot of
currently cached keys; it does not plan or compile additional variants.

The authoring-site generator diagnostics remain the fastest fix for invalid
signatures and compositions (`AIBOU092`), ambiguous duplicate providers
(`AIBOU093`), and mismatched shader-stage interfaces (`AIBOU094`). Runtime
surface reload diagnostics are returned by
`MaterialRegistry.TryReloadSurface(surface, module, out errors)`. A rejected
reload leaves the last-good composition, shader sources, and pipelines active;
successful compatible reload applies new defaults without discarding active
per-instance overrides. Inspect returned errors before changing the material
contract. `AIBOU_SURFACE_LAYOUT_INCOMPATIBLE` means the layout version or
parameter names/rows/types changed; bump `LayoutVersion`, migrate the affected
`.aiboumat` assets, recook, and activate the migrated layout through normal
surface registration rather than live reload. See the
[material-library tutorial](jam.md#discover-edit-and-migrate-a-material-library).

The `Aibou.Analyzers` project also reports maintainability and correctness diagnostics at compile time. `AIBOU020` requires a meaningful explanation beside warning pragmas or on `SuppressMessage`; `AIBOU070` flags empty catch blocks without an in-block rationale; `AIBOU071` flags null-forgiven nullable collection elements; `AIBOU072` flags inline duration literals passed directly to wait operations; and `AIBOU073` flags anonymous capacities and configuration keys. `AIBOU072` and `AIBOU073` are build errors across all production source, including `Aibou.World`; only test fixtures are excluded. The baseline uses repository-relative path, rule, syntax/context fingerprint, and occurrence count, so replacing one finding with a different syntax finding fails compilation. CI runs `scripts/verify-analyzer-policy.ps1` to validate the baseline and compare it with a full solution build. Use `-ValidateOnly` to check configuration without building. Prefer named/configured policy values rather than suppressing these checks.

## Memory budgets

Each `MemoryDomain` has an advisory threshold and an optional hard limit through `MemoryBudgetPolicy`. Profiles seed advisory thresholds; hosts can override individual domains with `AibouHostBuilder.ConfigureMemoryBudget`, and reapplying a profile preserves explicit overrides and hard limits. A hard limit is enforced by atomic reservations. `LinearArena`, `UnmanagedPool<T>`, content-cache admission, and RHI allocation paths reserve before committing allocations and release reservations on failure or retirement.

- D3D12 accounts committed allocation sizes returned by `GetResourceAllocationInfo`, including buffers, textures/render targets, upload/readback buffers, staging resources, and ray-tracing resources. Resources retained for GPU use stay charged until deferred COM release.
- Vulkan accounts physical `VkDeviceMemory` blocks once (including dedicated blocks), charging the complete block size and releasing it when its final suballocation retires.
- WebGPU does not expose physical heap sizes. Its limit covers logical estimates: bridge-aligned buffers and format-specific texture bytes across mips and layers, including compressed blocks and one current canvas image. These are not measured VRAM.

`MemoryDomainStats.BudgetBytes` remains the effective display limit for compatibility; the separate advisory and hard-limit fields retain their distinct meanings. Content cache policies (`Observe`, `Warn`, `Evict`, `Reject`) continue to control advisory behavior, while the smaller nonzero advisory or hard limit controls eviction and rejection.

## Metrics

| Meter | Instrument | Meaning |
|---|---|---|
| `Aibou.Core` | `aibou.frame.count` | Completed frames. |
| `Aibou.Core` | `aibou.frame.duration` | CPU frame duration in milliseconds. |
| `Aibou.Core` | `aibou.frame.managed_allocated` | Managed allocation bytes observed in frames. |
| `Aibou.Core` | `aibou.jobs.dispatch.count` | Parallel job dispatches. |
| `Aibou.Core` | `aibou.jobs.wait.duration` | Time spent waiting for parallel jobs in milliseconds. |
| `Aibou.Core` | `aibou.jobs.graph.nodes` | Nodes completed by compiled graph executions. |
| `Aibou.Core` | `aibou.jobs.graph.fault.count` | Compiled graph executions that faulted. |
| `Aibou.Core` | `aibou.jobs.graph.cancel.count` | Compiled graph executions cancelled by `Cancel` before all nodes ran; faults are counted separately. |
| `Aibou.Core` | `aibou.memory.bytes` | Tracked memory changes, with the memory domain as a tag. |
| `Aibou.Core` | `aibou.memory.budget_exceeded` | Memory budget exceedance events. |
| `Aibou.World` | `aibou.world.entity.count` | Active entity count per live world (`world.id` is an opaque process-local identifier). |
| `Aibou.Rendering` | `aibou.render.frame.cpu`, `aibou.render.frame.gpu` | CPU render time and latest device frame time in ms. GPU timestamps may lag; no sample is emitted when unavailable. |
| `Aibou.Rendering` | `aibou.render.draw.calls`, `aibou.render.pipeline.cache_misses` | Draws and misses tagged by `renderer.id`. |
| `Aibou.Rendering` | `aibou.render.assets.gpu.resident.bytes` | Uploader storage including fallback resources. |
| `Aibou.Content` | `aibou.content.gpu.resident.bytes` | Changes in mesh and texture storage attributed to content, excluding renderer fallbacks. Do not add this to the renderer gauge. |
| `Aibou.Content` | `aibou.content.load.queue.wait.duration`, `aibou.content.upload.queue.bytes` | Load queue wait in ms and change in pending upload bytes, not GPU completion time. |
| `Aibou.Development` | `aibou.development.reload.change` | Hot-reload changes processed, tagged by asset kind. |
| `Aibou.Development` | `aibou.development.reload.duration` | Synchronous hot-reload dispatch time in milliseconds. |
| `Aibou.Development` | `aibou.development.reload.error` | Asynchronous hot-reload failures, tagged by asset kind. |

Use the meter name to select engine metrics in a `MeterListener`, OpenTelemetry metrics pipeline, or `dotnet-counters`. GPU and content pipeline instruments are provided by their respective subsystems.

## Activities and EventSource

`Aibou.Core` emits frame, application startup and cooker activities. `Aibou.Content` traces loads, cache hits and upload enqueueing. `Aibou.Development` emits hot-reload change, asynchronous reload, and `ActivityKind.Server` remote asset push handshake activities. Handshake spans record HTTP method, URL path, response status, and success/rejection/error outcome. `Aibou-Core` is the EventSource provider, with verbose frame-completion and warning memory-budget events. `PerfettoTraceRecorder` writes bounded CPU spans, GPU spans, and counters as Chrome Trace JSON for loading in Perfetto or `chrome://tracing`.

Compiled-graph node, fault and cancellation metrics are snapshotted under the graph lock and emitted once after the terminal state is published and that lock is released. They are emitted before the scheduler signals that its graph drain is complete; a `Complete` waiter can return before the meter listener callback runs.

## Runtime collection

Start the application normally, then use its process ID. The trace provider filter enables `ActivitySource` activities; the runtime profiles add sampled thread-time and common runtime events:

```powershell
dotnet-counters collect --process-id <pid> --counters Aibou.Core,Aibou.World,Aibou.Development --format csv --output counters.csv --duration 00:00:00:30
dotnet-trace collect --process-id <pid> --profile dotnet-sampled-thread-time,dotnet-common --providers 'Aibou-Core:0xFFFFFFFF:5,Microsoft-Diagnostics-DiagnosticSource:0x3:5:FilterAndPayloadSpecs="[AS]*"' --duration 00:00:00:30
dotnet-gcdump collect --process-id <pid> --output aibou-heap.gcdump
dotnet-gcdump report aibou-heap.gcdump
```

`dotnet-counters` verifies live meter output, `dotnet-trace` captures EventSource and activity data, and `dotnet-gcdump` captures a managed heap snapshot for offline inspection. Keep heap dumps local; they can contain application data.

### Bounded local collection evidence

On 2026-12-16, a bounded local sample (300 frames over about 30 seconds; PID 23468) was collected with `dotnet-counters`, `dotnet-trace`, and `dotnet-gcdump` 10.0.750501 against .NET 11.0.1. The sample completed all 300 frames and ended with 10 entities. A 20-second counters capture produced 194 measurements: frame rate was 9–10/s, job dispatch rate 0–1/s, world entity count 3–8, and job-wait duration percentiles 0.02–24.12 ms. A 20-second trace produced a 2,428,270-byte `.nettrace`; Chromium conversion contained 606 events. The 195,040-byte heap dump parsed successfully and reported 705,653 heap bytes across 5,726 objects.

Raw collection files were not committed. To repeat against a running sample, use the commands above with its PID, then inspect the heap with `dotnet-gcdump report` and convert a trace with `dotnet-trace convert --format Chromium`.

On Windows ARM64, `dotnet run -c Release --project tests\Aibou.Benchmarks -- --perf-floor` measured 100,000 empty delegate calls in 3.1 ms and the same calls wrapped by `FrameProfilerMiddleware` with no listeners in 9.5 ms. Both measured zero calling-thread managed bytes. The difference includes the profiler's timing, GC sampling and ring-buffer writes, not just disabled instrumentation. Timing is observational; only allocations are gated for this pair.

Development file debounce, remote reconnect, and push-server polling constructors accept an optional `TimeProvider` and default to `TimeProvider.System`. `JobScheduler`, `RemoteChangeSource`, and `RemoteAssetPushServer` implement `IAsyncDisposable`; asynchronous disposal waits for worker or service-loop termination before releasing synchronization resources. The scheduler drains an active dispatch before signaling worker exit, including when disposal is requested by a callback, and synchronous disposal does not require synchronization-context pumping.

## Regression checks

`Aibou.UnitTests` verifies frame and job instruments through `MeterListener`, entity gauge values across reset and shutdown, hot-reload metrics and activities, and Perfetto JSON output. Job scheduler allocation tests also exercise dispatches and reusable compiled graphs with no diagnostics listener to ensure instrumentation remains allocation-free when disabled. `JobScheduler.LastGraphAllocatedBytes` reports worker-side managed allocations observed while executing the most recently completed graph.
