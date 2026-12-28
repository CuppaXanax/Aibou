# Aibou: A Modern Managed Game Engine

Aibou is a general-purpose, managed-first game engine written in modern C# and .NET 11 with full Native AOT compatibility (`<IsAotCompatible>true</IsAotCompatible>`).

Aibou is licensed under the [Apache License, Version 2.0](LICENSE). You can use it in commercial and closed-source games. Third-party components retain their [own licenses](THIRD-PARTY-NOTICES.md).

## Start a jam game

Install the template, generate a project anywhere, restore its local .NET tools
and run it with the dotnet CLI. A game needs .NET 11; it does not need a source
checkout, PowerShell, Node.js or `dxc.exe` on `PATH`.

```text
dotnet new install Aibou.Templates
dotnet new aibou-jam -n Moonlight -o C:\Games\Moonlight
cd C:\Games\Moonlight
dotnet tool restore
dotnet restore
dotnet build Windows\Moonlight.csproj -c Debug
dotnet run --project Windows\Moonlight.csproj -c Debug
```

The [jam workflow](docs/jam.md) covers local package feeds, cooking, browser
prerequisites, publishing and deployment. Use `dotnet tool run aibou -- publish`
to create a local ZIP; publishing never uploads.

## Build from source (Windows 11)

Engine contributors building `Aibou.slnx` from source (including from-source `JoltPhysics` and `browser-wasm` demos) need .NET 11, CMake, Ninja, Visual Studio C++ Build Tools, and the `wasm-tools` workload:

```powershell
winget configure -f tools\dev-toolchain.dsc.yaml
dotnet workload install wasm-tools
git config core.hooksPath .githooks
dotnet build Aibou.slnx -c Release -m:1
```

See [developer onboarding](docs/dev-onboarding.md) for individual `winget` commands and details.

## Compose a host

Use `AibouHostBuilder` directly for a platform-owned loop, or reference
`Aibou.GameApplication` for layered configuration and a managed loop. The
[GameApplication sample](samples/Aibou.Samples.GameApplication/Program.cs) runs
the [jam starter](docs/jam.md) on Windows. Use `dotnet watch --project samples\Aibou.Samples.GameApplication run`
for live editing, or `dotnet run --project samples\Aibou.Samples.GameApplication -- --aibou-run verify --aibou-software`
for a fixed-frame offscreen build check without a window. A deterministic run looks like this:

```csharp
using Aibou.GameApplication;

await using var game = GameApplicationBuilder.Create(args)
    .Configure(options => options.FixedDeltaTimeSeconds = 1.0 / 60)
    .Build();
game.RunFrames(60);
```

Later layers override earlier ones; `--Aibou:FixedDeltaTimeSeconds=0.02`
wins over both. Use `ConfigureHost` before `Build()` to add services, phases,
subsystems and frame middleware. The host borrows supplied instances and
disposes factory-created services. A stopped host cannot restart.

For a Microsoft Generic Host, reference `Aibou.Extensions.Hosting` and call
`AddAibouGameApplication()` on the host builder. Configure logging providers
on that host. Use ZLinq directly per query (`AsValueEnumerable()`) if desired.
See [framework contracts](docs/adr/ADR-0012-framework-contracts.md)
and the [refactor checklist](M1.REFACTOR.PLAN.MD).

## Solution Structure

| Project | Role |
|---|---|
| `src/core/Aibou.Core` | Spatial primitives (`Aibou.Core.Math`), shared deformation contracts (`Aibou.Core.Deformation`), hosting/DI (`AibouHostBuilder`), static memory provisioning (`LinearArena`, `UnmanagedPool<T>`, `FixedRingQueue<T>`, `MemoryBudgetTracker`), and zero-alloc `FrameProfiler`. |
| `src/graphics/Aibou.RHI` | Backend-independent Rendering Hardware Interface contracts (explicit barriers, Graphics/Compute/Transfer queues, bindless descriptor indices, indirect execution, RT/MeshShader capability tiers). |
| `src/graphics/Aibou.RHI.D3D12` | Direct3D 12 backend (`TerraFX.Interop.Windows` + `DxcShaderCompiler`) with hardware adapter selection, software fallback, GPU timestamp queries, and bindless SRV heap. |
| `src/graphics/Aibou.Rendering` | Extensible zero-alloc `RenderGraph` with automatic barrier synthesis, PBR + VRM 1.0 MToon shading, shadows, motion vectors, ACES HDR post-processing, and conventional LOD selection. |
| `src/core/Aibou.Content` | Decoupled asset & content pipeline: typed `AssetHandle<T>`, async loading, LRU eviction, `.aiboubin` binary codec, LOD + meshlet preprocessing, rigid GLB/glTF baking, and Native AOT-safe glTF 2.0 + VRM 1.0 importers. |
| `src/animation/Aibou.Animation` | Independent skeletal & morph-target animation subsystem (zero renderer dependency) exposing double-buffered prev/curr poses via `IDeformationProvider`. |
| `src/world/Aibou.World` | Optional World subsystem with generational `EntityId`, contiguous `TransformStorage`, unmanaged sparse-set `ComponentTable<T>`, phase-scheduled `IWorldSystem`, and `Actor` facade. |
| `samples/Aibou.Samples.ReferenceApp` | Managed C# reference application (headless benchmark + live interactive Direct3D 12 Win32 window rendering VRM 1.0 avatars). |
| `samples/Aibou.Samples.VirtualGeometry` | Direct3D 12 scene sample rendering a cooked virtual-geometry DAG with shared bounded residency and ordinary PBR materials. |
| `tests/Aibou.UnitTests`, `tests/Aibou.IntegrationTests` | xUnit tests, allocation regressions and end-to-end engine tests. |
| `tests/Aibou.Benchmarks` | `BenchmarkDotNet` micro- and macro-benchmark suite (`LinearArena`, `UnmanagedPool<T>`, 100k-entity `World` tick). |

## Content loading and ownership

`IContentManager` coalesces concurrent requests by normalized URI and asset kind.
Each caller may cancel its own wait without cancelling work shared by other callers.
Distinct reads/imports use a bounded, priority-aware queue (`MaxConcurrentLoads`,
`MaxQueuedLoads`); queue saturation fails that load and can be retried after capacity
is available. `TotalLoadQueueWait` and `LoadQueueWaitCount` expose cumulative queued
time and its sample count; the queue-wait histogram reports the distribution.
`CacheBudgetPolicy` defaults to `Observe`, preserving admission behavior while tracking
cache residency. `Warn` emits a warning when the configured budget is exceeded,
`Evict` first removes unpinned least-recently-used assets, and `Reject` refuses an
insertion or reload batch that cannot fit without publishing part of it. A returned
handle is cache-owned but not pinned: call `Retain(handle)`
for each long-lived owner and pair every successful retain with one `Release(handle)`
when that owner retires. Unretained content is eligible for LRU eviction; live model
dependencies and explicit child-handle retains protect their referenced assets.

The renderer continues to consume versioned `GpuUploadTicket`s through
`IContentManager`. An upload consumer can report completed allocation changes with
`ReportGpuResidency(ticket, bytes, isResident)`; allocation reports must match the
current version, while releases must match the version recorded as resident.
Content load/cache/upload instruments and activities are published through
`ContentDiagnostics` (`Aibou.Content` meter/activity source), with EventSource events
under `Aibou-Content`.

### Typed manifests, actions and material contracts

Reference the generator **as an analyzer** in a game project (adjust the relative path).
Reference the engine libraries used by your game normally. No generator assembly or
JSON reader is needed at runtime.

```xml
<ItemGroup>
  <ProjectReference Include="..\..\tools\Aibou.Content.Generator\Aibou.Content.Generator.csproj"
                    OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
  <AdditionalFiles Include="*.aibou-content.json;*.aibou-input.json" />
</ItemGroup>
```

`Game.aibou-content.json` uses C# identifiers for names. `dependsOn` accepts
unique names or qualified names such as `Textures.Brick`. Missing, ambiguous
or cyclic dependencies fail the build with `AIBOUCFG001`.

```json
{"namespace":"Game","className":"Assets","assets":[
  {"name":"SeedSan","kind":"Model","uri":"models/seed.glb","dependsOn":["Brick"]},
  {"name":"Brick","kind":"Texture","uri":"textures/brick.png"}
]}
```

`Game.aibou-input.json` supports `Digital`, `Axis1D` and `Axis2D`. Bindings
are optional: use a `KeyCode` name or an object with `InputBindingRecord`'s
camel-case fields and named enum values. Duplicate actions produce `AIBOUCFG002`.

```json
{"namespace":"Game","className":"GameActions","actions":[
  {"name":"Jump","kind":"Digital","bindings":["Space"]},
  {"name":"Move","kind":"Axis2D","bindings":[{"kind":"GamepadLeftStick"}]}
]}
```

```csharp
using Aibou.Rendering.Materials;
using Aibou.RHI;
using System.Numerics;

namespace Game;

[AibouMaterialContract("Game/Ocean")]
public readonly partial struct Ocean
{
    [MaterialScalar("Tide")] public float Tide { get; }
    [MaterialVector("Pearl")] public Vector4 Pearl { get; }
    [MaterialTexture("BaseColor")] public RHITextureHandle BaseColor { get; }
}
```

```csharp
var loaded = await Assets.LoadAllAsync(content);
GameActions.RegisterAll(input);
var ocean = Ocean.Bind(instance);

// After input.Update, in the frame loop:
if (input.WasPressed(GameActions.Jump) && loaded.TryGet(Assets.Models.SeedSan, out var model))
{
    ocean.SetTide(1f);
    ocean.SetPearl(Vector4.One);
    ocean.SetBaseColor(texture, bindlessIndex);
}
```

`Assets.All` and `Assets.GetDependencies(Assets.Models.SeedSan)` are read-only
spans in declaration order. Loading follows dependency order. The returned value
does not pin assets: pass `reuse: loaded` to revalidate without allocating on a
warm hit. Cold loads and actual async suspensions can allocate. `IContentManager`
loads `Model`, `Material` and `Texture` by URI. If a manifest also declares `Mesh`,
`Audio` or `Shader`, supply an `Assets.IExternalLoader` as the second argument
to resolve mesh handles, sound handles or shader assets. The loader owns those
resources; omit `reuse` when replacing them.

`RegisterAll` creates and activates the map. Its static IDs belong to the most
recently registered manager. `Bind` checks the template, numeric parameter kinds
and graph texture slots once. Cache the returned value per instance, whether
the contract is a partial class or readonly partial struct. Member names determine
setter names; attribute strings name the parameters on the template.

### Offline cooking and pak delivery

`Aibou.Cooker cook --source <dir> --output <dir> --target <windows|linux|web>
[--configuration <Debug|Release>]` drives the same registered `IAssetCooker`
pipeline for every asset kind. Content hashes, cooker version, target, settings and
dependency hashes determine reuse; cooked bytes are stored in the `objects\`
content-addressed store and described by `cook-manifest.json`. Runtime hosts consume the target-specific pak layout and
`package\manifest.json`: desktop uses shared/per-level paks; web uses
hash-named level/shared bundles.

Pak entries default to 16-byte alignment, recorded as a log2 byte in the table;
cookers can request larger power-of-two alignment (for example, 4 KiB for future
direct GPU uploads). The archive is mapped once and entries are sliced from that
view, so 64 KiB per-entry padding is unnecessary. Each entry stores a codec ID and
raw 32-byte SHA-256; `AibouPakArchive.OpenReadStream` decodes incrementally and
verifies the hash at EOF. Passing `verifyHash: false` is reserved for a trusted
package path validated out of band.

Desktop packages split cooked assets into a shared pak and stable per-level
paks using level membership from the cooked `LevelStreamingManifest` dependency
graph; web packages use hash-named, codec-`None` bundles plus a revalidated
manifest and Cache Storage. `LevelStreamer` prefetches bundles before loading
a cell and releases their in-memory archives when it unloads.
Web bundles are served with precompressed `.br`/`.gz` HTTP `Content-Encoding`,
not browser-side per-entry decompression. See [the jam workflow](docs/jam.md)
and [ADR-0004](docs/adr/ADR-0004-content-and-animation-decoupling.md) for the
layout and browser compatibility findings.

### Ownership and lifetime annotations

Public engine APIs may declare ownership contracts with the attributes in
`Aibou.Core.Diagnostics`: `[Borrowed]` values cannot escape or be transferred,
`[Owned]` values must be disposed or handed off, `[TransfersOwnership]` marks
parameters that accept a handoff, `[FrameScoped]` values cannot outlive their
frame, `[ThreadAffine]` APIs require calls from thread-affine code, and
`[MustDispose]` marks resources that callers must release. The analyzer checks
high-confidence local aliases, direct ownership handoffs, closure/return/field
escapes, and use across `await`; it is not a whole-program or path-sensitive
ownership proof. `LinearArena`, `UnmanagedPool<T>`, and `AibouPakArchive`
declare their disposal requirements; archive-open factories return owned
archives, and `AibouHost` takes ownership of its frame arena. Archive creation
borrows its output and entries, middleware frame contexts are frame-scoped, and
arena reset/host frame execution are thread-affine. The ownership analyzer rule ledger is
`tools/Aibou.Analyzers/AnalyzerReleases.Unshipped.md`.

## Architecture & Evaluation Deliverables

- [Architecture & Subsystem Dependency Diagram](docs/architecture.md)
- [Authoring in C#: kernels and recipes](docs/csharp-authoring.md)
- [Inspecting live render resources, profiling passes and gating performance regressions](docs/rendering/render-graph-diagnostics.md)
- [Device quality profiles, capability fallbacks and renderer budgets](docs/graphics/device-quality.md)
- [Comparing captured frames and gating visual regressions](docs/rendering/frame-comparison.md)
- [Engine & Frame Lifecycle](docs/frame-lifecycle.md)
- [Framework engineering standard](docs/engineering-standard.md)
- [ADR-0001: Managed-First Hosting & Static Provisioning](docs/adr/ADR-0001-managed-first-hosting-and-memory.md)
- [ADR-0002: RHI & Direct3D 12 Backend](docs/adr/ADR-0002-rhi-and-d3d12-backend.md)
- [ADR-0003: Extensible Render Graph & Scalability](docs/adr/ADR-0003-render-graph-and-scalability.md)
- [ADR-0004: Content Pipeline & Independent Animation](docs/adr/ADR-0004-content-and-animation-decoupling.md)
- [ADR-0005: COM-Inspired Native AOT ABI](docs/adr/ADR-0005-com-inspired-native-aot-abi.md)
- [ADR-0006: .NET Ecosystem Evaluation](docs/adr/ADR-0006-ecosystem-evaluation.md)
- [ADR-0013: Gameplay systems, from playable demos to a standard library (proposed)](docs/adr/ADR-0013-gameplay-systems.md)
- [ADR-0014: Execution phases and gameplay lifecycle (proposed)](docs/adr/ADR-0014-execution-phases-and-gameplay-lifecycle.md)
- [ADR-0015: Application, game session and world lifetimes (proposed)](docs/adr/ADR-0015-application-session-and-world-lifetimes.md)
- [ADR-0016: Frame-aware asynchronous programming (proposed)](docs/adr/ADR-0016-frame-aware-async.md)
- [ADR-0017: Editor hosting and play-in-editor isolation (proposed)](docs/adr/ADR-0017-editor-hosting-and-play-isolation.md)
- [ADR-0018: Programmable virtual production](docs/adr/ADR-0018-virtual-production.md)
- [ADR-0019: Geometry-guided rotoscoping and 2D animation (proposed)](docs/adr/ADR-0019-geometry-guided-2d-animation.md)
- [ADR-0020: Sandbox tools and player-built constructions (proposed)](docs/adr/ADR-0020-sandbox-tools-and-constructions.md)
- [ADR-0021: Locomotion, possession and shared control (proposed)](docs/adr/ADR-0021-locomotion-and-shared-control.md)
- [ADR-0022: Persistent populations across streamed cells (proposed)](docs/adr/ADR-0022-persistent-populations.md)
- [ADR-0023: Game UI, drawing surfaces and embedded editor views (proposed)](docs/adr/ADR-0023-ui-surfaces-and-editor-viewports.md)
- [ADR-0024: From a live Playground experiment to a published toy (proposed)](docs/adr/ADR-0024-playground-and-arcade.md)
- [ADR-0025: Playable test failures and network inspection (proposed)](docs/adr/ADR-0025-playable-test-failures.md)
- [ADR-0026: Destruction, deformation and water as optional simulation inputs (proposed)](docs/adr/ADR-0026-physical-world-adapters.md)
- [ADR-0027: Streamed world authoring and independent view profiles (proposed)](docs/adr/ADR-0027-streamed-worlds-and-view-profiles.md)
- [Rendering & Engine Capability Matrix](docs/capability-matrix.md)
- [Staged Roadmap Toward AAA Rendering](docs/roadmap.md)
- [Performance Measurements & Critical Assessment](docs/evaluation.md)
- [Gameplay GC benchmark: LINQ, ZLinq, loops and optional Satori](docs/gameplay-gc.md)
- [Diagnostics & Profiling](docs/diagnostics.md)

## Quick Start (Windows ARM64 / x64)

The browser bridges are authored in strict TypeScript under the WebGPU, Web Platform,
and Web Audio projects' `ts` directories. Run `npm ci` followed by
`npm run build:ts` to emit their committed `wwwroot` ES modules after editing the
TypeScript; plain `dotnet build` and packing use the committed modules. Game projects receive these prebuilt modules from NuGet and do not
need Node.js. Use
`npm run typecheck:ts` to check without emitting.

## Reproduce CI locally

`build.ps1` is the engine-contributor entry point. Run these from the repository
root with PowerShell 7.2+ and the CI tools required by the selected stages:

```powershell
# Fast, hermetic tests (default loop)
./build.ps1 build test

# Include integration tests and external-resource categories
./build.ps1 build test -Loop outer

# Run the Windows CI sequence
./build.ps1 ci
```

Use `./build.ps1 -List` to see all available stages. The inner loop skips tests
tagged `Gpu`, `Media`, `Network`, or `Slow`; outer runs those categories too.

```powershell
# Run unit & zero-allocation regression tests
dotnet test tests\Aibou.UnitTests -c Release

# Run managed C# Reference Application on Direct3D 12
dotnet run --project samples\Aibou.Samples.ReferenceApp\Aibou.Samples.ReferenceApp.csproj -c Release -- --frames 360 --dump-frame

# Run the virtual-geometry scene sample (use --software for the WARP adapter)
dotnet run --project samples\Aibou.Samples.VirtualGeometry\Aibou.Samples.VirtualGeometry.csproj -c Release -- --frames 180

# Run GC stress benchmark (2 MiB/frame gameplay churn)
dotnet run --project samples\Aibou.Samples.ReferenceApp\Aibou.Samples.ReferenceApp.csproj -c Release -- --frames 360 --gc-stress

# Run live Direct3D 12 window rendering a VRM 1.0 avatar
dotnet run --project samples\Aibou.Samples.ReferenceApp -c Release -- --window --vrm assets\Seed-san.vrm

# Profile CPU/GPU render passes, uploads, draw calls, barriers, and GC counters.
# Open the generated Chrome Trace JSON in https://ui.perfetto.dev.
dotnet run --project tests\Aibou.Benchmarks -c Release -- --anime-crowd --trace crowd.json
dotnet run --project tests\Aibou.Benchmarks -c Release -- --eve-fleet --trace fleet.json

# D3D12 scene stress: all scenes, one scene with pass timings, or a live window.
dotnet run --project tests\Aibou.Benchmarks -c Release -- --scene-suite
dotnet run --project tests\Aibou.Benchmarks -c Release -- --scene-suite battle --passes
dotnet run --project tests\Aibou.Benchmarks -c Release -- --scene-window street

# Deterministic CPU performance floors (adapter-independent; thresholds can be
# overridden with AIBOU_PERF_MAX_* environment variables).
dotnet run --project tests\Aibou.Benchmarks -c Release -- --perf-floor

# Short fixed-input virtual-geometry tuning/budget profile (requires D3D12).
dotnet run --project tests\Aibou.Benchmarks -c Release -- --vg-bench --ci
```

`--scene-suite [scene]` and `--scene-window <scene>` accept `skyline`, `battle`,
`garden`, `street`, `candles`, `knights`, and `castle`. The offscreen suite uses
1280×720, 35 warmup and 60 timed frames, and a fixed 1/60 s simulation step.
FPS includes the final GPU wait; CPU excludes frame-fence wait. GPU times use
delayed D3D12 timestamps (nearest-rank p99 is the maximum of 60). Draws are
the renderer's mean per-frame counter including shadows, allocations cover
the whole process, scene triangles count instances before frustum and face
culling, and Local counts point and spot lights. Add `--capture-rgba` to save
one `aibou-<scene>.rgba` readback per scene after timing, in the working directory.

`skyline` builds 144 blocks with 576 towers, 200 PBR materials, 576 street
lights, and 55 aircraft. `battle` animates 1,000 characters in four squads,
with 16 mechs, 176 moving or pulsing lights, and 320 smoke particles. Each
character shares one bone palette across all its primitives. Object counts
include individual render primitives and particles; material counts include
only distinct handles actually used. The suite checks character framing and
palette coverage every frame, and checks skeletal motion after warmup.

Optional Battle assets live under the ignored `assets` directory. Each
missing file independently falls back to 250 procedural characters; no
downloads are performed at runtime. Use `assets/Seed-san.vrm` (Seed-san by
VirtualCast, Inc.) and the following [madjin/vrm-samples](https://github.com/madjin/vrm-samples)
files, flattened under `assets/vrm-samples/`: `Avatar_Orion.vrm` (Polygonal
Mind), `vroid/fem_vroid.vrm` and `vroid/masc_vroid.vrm` (jin). Check the
upstream terms and embedded metadata before redistributing models.

`--trace` records the 60 measured frames of the 25-character crowd or 50,000-ship
fleet scenario. D3D12 pass timestamps arrive after its three-frame query latency;
WebGPU reports an empty GPU pass span because its bridge does not expose timestamp
queries. CPU pass timing and upload counters remain available on WebGPU.

## Draw editable pencil cels without a renderer

Run `dotnet run -c Release --project samples\Aibou.Samples.Pencil` to generate
the [raster pencil study](docs/raster-pencil.md), including a blue construction pass,
an expression correction, a brush sheet and a reopenable exposure sheet.

## Bake procedural parts without a renderer

Keep the C# recipe as the source. Pass ordinary `AibouMesh` and `AibouMaterial`
objects to `Aibou.Content.Exporters.GltfSceneBuilder` **before** registering
runtime handles. Place a pivot at a joint and offset the child geometry from it:

```csharp
var scene = new GltfSceneBuilder();
int pivot = scene.AddNode("Hinge");
scene.AddNode("Door", panelMesh, brass,
    new Aibou.Core.Math.Transform(Vector3.UnitX, Quaternion.Identity, Vector3.One), pivot);
using var output = File.Create("door.glb");
scene.WriteGlb(output);
```

Reusing a mesh object shares vertex/index data, even across different paints.
Supply CCW triangles, local transforms and untextured metallic-roughness materials.
Normals and tangents can be omitted for the entire mesh. `WriteGlb` exports LOD 0,
not the concatenated simplification levels. `WriteGltf` writes inspectable JSON
with embedded bytes for external tools; Aibou's importer accepts **binary GLB**.
Neither path exports textures, shader graphs, skins, morphs or animation. Provide
an explicit portable paint and a rigid pose. A `.vrm` file requires more than a
mesh: humanoid bone mapping, skinning and avatar metadata are separate concerns.

On GLB load, use `AibouModel.Nodes` for rigid instances. In parent-first order,
compute `world[i] = node.LocalTransform.ToMatrix() * parentWorld` (identity for a root).
Draw `node.PrimitiveCount` bindings from `model.Primitives` starting at
`node.FirstPrimitive` using that matrix. An empty node array retains the flat
primitive path. Nodes are instances, so multiple nodes can use the same binding.

Try the [Bellhop puppet recipe](demos/Bellhop/Puppet.cs) without starting the game:

```powershell
dotnet run -c Release --project demos\Bellhop\Bellhop.csproj -- --bake-pip demos\Bellhop\bin\Pip.glb
```
