# Engine & Frame Lifecycle

This guide covers how an Aibou application starts, runs a frame and shuts down. It starts at `AibouHostBuilder.Build()`, follows one `AibouHost.Tick` through the middleware pipeline, every `IEngineSubsystem`, the `EntityWorld` phases and the `RenderGraph` stages, and ends at `IRhiDevice.Present`. The last sections cover `Stop()` and `Dispose()`.

Every type, member and number here comes from the code under `src/`. File references are relative to the repository root.

> **Applies to:** `Aibou.Core` (`Aibou.Core.Hosting`, `Aibou.Core.Time`, `Aibou.Core.Memory`), `Aibou.GameApplication`, `Aibou.Runtime`, `Aibou.World`, `Aibou.World.Networking`, `Aibou.World.Rendering`, `Aibou.Physics`, `Aibou.Animation`, `Aibou.Content`, `Aibou.Rendering`, `Aibou.Development`, `Aibou.Platform.Windows` / `.Linux` / `.Web`.

## In this article

1. [Overview & philosophy](#1-overview--philosophy)
2. [End-to-end engine lifecycle](#2-end-to-end-engine-lifecycle)
3. [Subsystem `ExecutionOrder` reference](#3-subsystem-executionorder-reference)
4. [Inside one frame](#4-inside-one-frame)
   - [4.1 The `IFrameMiddleware` pipeline](#41-the-iframemiddleware-pipeline)
   - [4.2 Fixed-step vs. variable-step simulation](#42-fixed-step-vs-variable-step-simulation)
   - [4.3 `EntityWorld` phase ordering](#43-entityworld-phase-ordering)
   - [4.4 `RendererSubsystem` & `RenderGraph`](#44-renderersubsystem--rendergraph)
   - [4.5 The frame arena & the 0 B/frame contract](#45-the-frame-arena--the-0-bframe-contract)
5. [Coming from Unity?](#5-coming-from-unity)
6. [Common pitfalls & best practices](#6-common-pitfalls--best-practices)

---

## 1. Overview & philosophy

The Aibou frame is built from two familiar .NET ideas:

| Idea | Borrowed from | Aibou type |
|---|---|---|
| Composition root and DI container, frozen at build time | ASP.NET Core `WebApplicationBuilder` / `IServiceProvider` | `AibouHostBuilder`, `IAibouServiceProvider`, `GameApplicationBuilder` |
| An "onion" request pipeline, where each layer decides when to call `next` | ASP.NET Core middleware | `IFrameMiddleware`, `FrameDelegate` |
| An explicit game loop with `Initialize` / `Update` / `Draw` and a fixed or variable timestep | XNA / MonoGame `Game` | `IEngineSubsystem.Initialize` / `Tick` / `Shutdown`, `SimulationClock` |

These choices follow directly:

- **No hidden callbacks.** The engine never scans assemblies for magic method names, as Unity does with `Update` or `OnRenderImage`. Anything that runs each frame is registered explicitly on the builder or the world. Each registration is a factory delegate (`AddSubsystem`, `UseFrameMiddleware`, `AddSingleton`, `EntityWorld.AddSystem`, `AddRenderPass`).
- **Deterministic order.** Subsystems are sorted once in `AibouHostBuilder.Build()`. The sort key is phase rank, then `ExecutionOrder`, then registration index. That sorted array is used for `Initialize`, `Tick` and, reversed, for `Shutdown`. Within a world phase, systems run in registration order. Render passes are sorted by `Stage`, then `Order`, then registration.
- **Composable.** Cross-cutting concerns wrap the frame as middleware: hot reload (`ReloadPumpMiddleware`), profiling (`FrameProfilerMiddleware`) and frame recording (`FrameRecordingMiddleware`). None of them is baked into the engine core.
- **Allocation-free steady state.** The middleware chain is compiled into one delegate at construction time. The `FrameContext` is a single reused instance. Transient per-frame memory comes from an unmanaged `LinearArena` that is reset every frame (see [§4.5](#45-the-frame-arena--the-0-bframe-contract)).

---

## 2. End-to-end engine lifecycle

```mermaid
flowchart TD
    subgraph BUILD["1 · Build — AibouHostBuilder.Build()"]
        B1["Freeze builder<br/>(one Build per builder)"] --> B2["TryAdd MemoryBudgetTracker<br/>+ default SimulationClock"]
        B2 --> B3["Construct every IEngineSubsystem<br/>(factories run in registration order)"]
        B3 --> B4["Sort: phase rank → ExecutionOrder → registration index"]
        B4 --> B5["Construct IFrameMiddleware instances"]
        B5 --> B6["Allocate frame LinearArena<br/>(default 8 MiB, 64-byte aligned)"]
        B6 --> B7["new AibouHost: compile middleware<br/>chain into one FrameDelegate"]
    end

    subgraph START["2 · Start — AibouHost.Start() (or lazily on first Tick)"]
        S1["Initialize(services) in sorted order<br/>-100 Platform → -99 Presentation → -50 Content<br/>→ -40 SceneStack → -30 NetTickDriver → -20 EntityWorld<br/>→ -10 Animation → 80 Audio → 100 Renderer"]
        S1 -->|exception| S2["Shutdown() already-initialized<br/>subsystems in reverse, rethrow"]
    end

    subgraph FRAME["3 · Per frame — AibouHost.Tick(dt)"]
        F1["FrameArena.Reset()"] --> F2["FrameIndex++ · DeltaTimeSeconds = dt"]
        F2 --> F3["SimulationClock.BeginFrame(dt, FrameIndex)<br/>clamp · scale · accumulate · alpha"]
        F3 --> F4["Publish per-domain deltas on FrameContext"]
        F4 --> M1["IFrameMiddleware #1 (outermost)<br/>e.g. FrameProfilerMiddleware"]
        M1 --> M2["IFrameMiddleware #N<br/>e.g. ReloadPumpMiddleware → CommitReloads"]
        M2 --> T0["ExecuteSubsystems: Tick(context) in sorted order"]
        T0 --> T1["-100 PlatformSubsystem.PumpEvents"]
        T1 --> T2["-99 RenderPresentationSubsystem<br/>IsClosing / TryConsumeResize"]
        T2 --> T3["-50 ContentManager.CommitReloads"]
        T3 --> T4["-40 SceneStack.OnUpdate"]
        T4 --> T5["-30 NetTickDriver (if networked)"]
        T5 --> W0["-20 EntityWorld.Tick"]
        W0 --> W1["PrePhysics → Actor.OnTick"]
        W1 --> W2["while TryConsumeFixedStep():<br/>fixed callbacks → Actor.OnFixedTick → FixedPhysics"]
        W2 --> W3["PostPhysics → PropagateSpatial → RenderSync<br/>→ FlushPendingDespawns"]
        W3 --> T6["-10 AnimationSubsystem"]
        T6 --> T7["80 IAudioDevice.Tick"]
        T7 --> R0["100 RendererSubsystem.Tick"]
        R0 --> R1["FrameObjectUploader.BeginFrame(slot)<br/>content uploads · lighting build"]
        R1 --> R2["IRhiDevice.BeginFrame → PrepareFrameObjects"]
        R2 --> R3["RenderGraph: Shadow → Geometry → Lighting<br/>→ PostProcess → Overlay"]
        R3 --> R4["Submit → EndFrame → Present(vsync)"]
        R4 --> M3["Unwind middleware 'after' code"]
    end

    subgraph SHUT["4 · Shutdown"]
        X1["AibouHost.Stop(): Shutdown() in REVERSE sorted order<br/>100 Renderer (WaitIdle first) … -100 Platform"]
        X1 --> X2["AibouHost.Dispose(): service provider disposes<br/>host-owned instances in reverse construction order"]
        X2 --> X3["FrameArena.Dispose()"]
    end

    BUILD --> START --> FRAME
    M3 -->|"!ShouldExit"| F1
    M3 -->|"ShouldExit / IsExitRequested / cancellation"| SHUT
```

### Phase-by-phase reference

| Phase | Entry point | What happens (source of truth) |
|---|---|---|
| **Build** | `AibouHostBuilder.Build()` (`src/core/Aibou.Core/Hosting/AibouHostBuilder.cs`) | Freezes the builder; a builder can be built or configured only once, and a failed build cannot be retried. Registers `MemoryBudgetTracker` and a default `SimulationClock` if absent. **Constructs every subsystem now**, in registration order. Sorts by phase rank, then `ExecutionOrder`, then registration index. Constructs middleware and allocates the frame arena. |
| **Start** | `AibouHost.Start()` | Calls `IEngineSubsystem.Initialize(IAibouServiceProvider)` in sorted order. On failure, only the subsystems that already initialized are shut down, in reverse, before rethrowing (an `AggregateException` if cleanup also fails). A stopped host cannot be restarted. `Tick` calls `Start()` automatically if you have not. |
| **Frame** | `AibouHost.Tick(double deltaTimeSeconds)` | Resets the arena, advances counters and the `SimulationClock`, then invokes the compiled pipeline. The terminal of the pipeline is `ExecuteSubsystems`, which calls `Tick(FrameContext)` on each subsystem in sorted order. |
| **Loop** | `AibouHost.RunFrames(int, double fixedDt = 1/60)`, `GameApplication.Run(CancellationToken)` | Calls `Tick` repeatedly until `FrameContext.ShouldExit` is set (or the token is cancelled). |
| **Stop** | `AibouHost.Stop()` | Calls `Shutdown()` in **reverse** sorted order and aggregates failures. Services stay alive. |
| **Dispose** | `AibouHost.Dispose()` / `DisposeAsync()` | Calls `Stop()`. Then `AibouServiceProvider.Dispose()` disposes **host-owned** instances in reverse resolution order. Finally the frame arena is freed. |

### How `Aibou.GameApplication` wraps the host

`GameApplicationBuilder` (`src/core/Aibou.GameApplication/`) layers typed configuration on top of an `AibouHostBuilder`:

- **Configuration layers.** `GameApplicationConfigLayer` defines `Engine` → `Game` → `Platform` → `Development` → `Player` → `CommandLine`; higher layers override lower ones. Command-line overrides use `--Aibou:Key=value`, for example `--Aibou:FixedDeltaTimeSeconds=0.0166`.
- **Configuration defaults.** `GameApplicationConfiguration` defaults to `Name = "Aibou Game"`, `FixedDeltaTimeSeconds = 1/60` and `MaxDeltaTimeSeconds = 0.1`. `Validate()` requires `MaxDeltaTimeSeconds >= FixedDeltaTimeSeconds`.
- **Clock and host.** `GameApplicationBuilder.Build()` calls `TryAddSingleton(new SimulationClock { FixedDeltaTime, MaxDeltaTime })` from the configuration, then `HostBuilder.Build()`. Use `ConfigureHost(Action<AibouHostBuilder>)` to register subsystems and middleware.

`GameApplication` members:

| Member | Behaviour |
|---|---|
| `Start()` | Calls `host.Start()` inside an `Aibou.Application.Startup` `Activity`. |
| `RunFrames(n)` | Calls `host.RunFrames(n, FixedDeltaTimeSeconds)`. This is deterministic: every frame uses exactly the fixed delta. |
| `Run(CancellationToken)` | A `Stopwatch`-driven variable-step loop. It calls `host.Tick(delta > 0 ? Math.Min(delta, 0.25) : FixedDeltaTimeSeconds)` while `!IsExitRequested` and the token is not cancelled. **`Run` does not call `Stop()`**; disposing the application does. |
| `RunMain(CancellationToken)` | Process entry helper. Returns exit code `2` for invalid arguments. In `AibouRunMode.Verify` it runs `RunFrames` followed by every registered `IAibouRunCheck`, and can write a result JSON. Otherwise it returns `0`, or `1` on an unhandled exception. |
| `Dispose()` | Calls `host.Dispose()`, which runs the shutdown sequence above. |

---

## 3. Subsystem `ExecutionOrder` reference

`IEngineSubsystem` (`src/core/Aibou.Core/Hosting/IEngineSubsystem.cs`):

```csharp
public interface IEngineSubsystem : IDisposable
{
    string Name { get; }
    int ExecutionOrder => 0;
    void Initialize(IAibouServiceProvider services);
    void Tick(FrameContext context);
    void Shutdown();
}
```

The table lists every `IEngineSubsystem` implementation in `src/`, in tick order. Lower values tick earlier and shut down later.

| `ExecutionOrder` | Subsystem | Assembly | Registered by | Responsibility per frame |
|---:|---|---|---|---|
| **-100** | `WindowsPlatformSubsystem` | `Aibou.Platform.Windows` | `UseWindowsPlatform` | Pumps OS events. Sets `context.ShouldExit = true` when the pump reports quit. `Shutdown` is a no-op; `Dispose` destroys the window. |
| **-100** | `LinuxPlatformSubsystem` | `Aibou.Platform.Linux` | `UseLinuxPlatform` | Same as Windows. Also calls `PumpPendingRefresh()` on the accessibility settings. |
| **-100** | `WebPlatformSubsystem` | `Aibou.Platform.Web` | `UseWebPlatform` | Same as Windows. |
| **-99** | `RenderPresentationSubsystem` (internal) | `Aibou.Rendering` | `AddRenderer` / `AddRenderGraph`, via `AddSubsystem(..., "Default", executionOrder: -99)` | `Initialize`: `ConfigureSwapChain(windowHandle, width, height)`. `Tick`: `window.IsClosing` sets `ShouldExit`; `TryConsumeResize` calls `RendererSubsystem.Resize`. |
| **-50** | `ContentManager` | `Aibou.Content` | `AddContentSystem` | `Initialize` registers `IContentProvider` and `IAssetImporter` services. `Tick` records the current frame and, when `HotReloadFeature.IsSupported`, calls `CommitReloads()`. `Shutdown` disposes. |
| **-40** | `SceneStack` | `Aibou.Runtime` | `AddRuntime` (with `GameClock` and `IAppLifecycle`) | `Initialize` registers `AddFixedStepCallback(ExecuteFixedUpdate, order: -40)`. `Tick` flushes transitions, calls `GameClock.Advance`, then runs `IGameScene.OnUpdate` from the lowest scene that `BlocksUpdateBelow` upward, then flushes again. `Shutdown` calls `OnExit` in reverse. |
| **-30** | `NetTickDriver` | `Aibou.World.Networking` | `AddNetServer` / `AddNetClient` | Claims the fixed-step driver (throws if already claimed) and sets `FixedDeltaTime = 1 / TickRateHz`. Each tick: `ProcessTransportEvents` → `world.StepFixed` → `CurrentTick++` → `FlushTick`, up to `MaxCatchUpTicksPerFrame` (64). Ends with `PublishFixedStep`. |
| **-20** | `EntityWorld` | `Aibou.World` | `AddWorld` / `AddWorld2D` / `AddWorldNonSpatial` | Runs the world phases and owns the fixed-step loop when it is the driver. See [§4.3](#43-entityworld-phase-ordering). |
| **-10** | `AnimationSubsystem` | `Aibou.Animation` | `AddAnimationSystem` (aliased as `IAnimationSystem` and `IDeformationProvider`) | Advances animation instances by `UpdatePolicy`: `Simulation` uses `AnimationDeltaTimeSeconds`, `Unscaled` uses `RenderDeltaTimeSeconds`, `Manual` uses 0. Runs a parallel-for when there are ≥ 32 skeletal instances, a `JobScheduler` exists and the platform is not the browser. |
| **80** | `IAudioDevice` implementations: `NullAudioDevice`, `XAudio2Device`, `Sdl3AudioDevice`, `WebAudioDevice` | `Aibou.Audio`, `.XAudio2`, `.Sdl3`, `.WebAudio` | `AddNullAudio`, `UseXAudio2` (Windows), `UseSdl3Audio` (Linux), `UseWebAudio` (browser) | Audio device service. `Shutdown` releases voices. Registered with `AddSingleton(instance)`, so the instance is **borrowed** and the host never disposes it. |
| **100** | `RendererSubsystem` | `Aibou.Rendering` | `AddRenderer` (= `AddStandard3DRenderer`) / `AddRenderGraph` | Builds and executes the render graph, then presents. See [§4.4](#44-renderersubsystem--rendergraph). |

### How the sort key really works

`AibouHostBuilder.Build()` orders subsystems by **(phase rank, order, registration index)**:

1. **Phase rank.** Phases come from `AddPhase(name, HostPhaseOptions { After, Before, Aliases })` and are ranked by a stable topological sort over declaration order and the `Before`/`After` constraints. `"Default"` ranks at the position where it was first declared, either through `AddPhase` or through the first `AddSubsystem(..., "Default", ...)` call, such as the one in `RegisterRenderer`. If it is never declared, it ranks last. **Phase rank beats `ExecutionOrder`:** a subsystem in an earlier phase ticks first, whatever its number.
2. **Order.** `AddSubsystem(factory)` registers the subsystem in `"Default"` with the sentinel `int.MinValue`, which means "use the subsystem's `ExecutionOrder` property". `AddSubsystem(factory, phase, executionOrder = 0)` uses the **explicit argument and ignores the property**.
3. **Registration index.** Breaks ties. For example, a platform subsystem and another `-100` subsystem tick in the order they were registered.

---

## 4. Inside one frame

### 4.0 Frame prologue (before any user code)

`AibouHost.Tick(dt)` runs this prologue before the pipeline starts:

| Step | Code | Notes |
|---|---|---|
| 1 | `_frameArena.Reset()` | All arena memory from the previous frame is invalid from this point. |
| 2 | `FrameIndex++`, `DeltaTimeSeconds = dt` | `FrameIndex` is a `ulong`. |
| 3 | `_clock.BeginFrame(dt, FrameIndex)` | Clamps, scales and accumulates. See [§4.2](#42-fixed-step-vs-variable-step-simulation). |
| 4 | `TotalTimeSeconds += dt` | Raw, unclamped time. |
| 5 | Publish per-domain deltas | `WallClockDeltaTimeSeconds` = clock `RawDeltaTime`. `SimulationDeltaTimeSeconds` = clock `DeltaTime`. `FixedDeltaTimeSeconds`. `RenderDeltaTimeSeconds` = clock `UnscaledDeltaTime`. `AnimationDeltaTimeSeconds` = clock `DeltaTime`. `FixedInterpolationAlpha`. |
| 6 | `_pipeline(_frameContext)` | The middleware chain is entered, ending in `ExecuteSubsystems`. |

`FrameContext.GetDeltaTime(TimeDomain)` gives typed access to all of these deltas. The domains are `Real`, `Unscaled`, `Simulation`, `Fixed`, `Interpolation`, `Animation` and `Network`. `NetworkDeltaTimeSeconds` is the **raw** wall-clock delta.

### 4.1 The `IFrameMiddleware` pipeline

```csharp
public delegate void FrameDelegate(FrameContext context);

public interface IFrameMiddleware
{
    void Invoke([FrameScoped] FrameContext context, FrameDelegate next);
}
```

Middleware forms an onion around the whole subsystem tick. **Middleware registered earlier wraps middleware registered later.** The `AibouHost` constructor builds the chain once, from the last registration inward to the first, with `ExecuteSubsystems` as the innermost delegate. No closures or lists are allocated per frame.

```text
UseFrameMiddleware(A); UseFrameMiddleware(B);

A.before → B.before → [ Tick -100 … Tick 100 (incl. Present) ] → B.after → A.after
```

**Example: a custom middleware**

This example uses only real APIs: `IFrameMiddleware`, `FrameDelegate`, `FrameContext.FrameArena` (a `LinearArena`) and `AibouHostBuilder.UseFrameMiddleware`.

```csharp
using Aibou.Core.Hosting;

public sealed class FrameScratchMiddleware : IFrameMiddleware
{
    public void Invoke(FrameContext context, FrameDelegate next)
    {
        Span<float> scratch = context.FrameArena.Allocate<float>(256, zeroInit: true); // valid this frame only
        next(context);                                     // inner middleware + every IEngineSubsystem.Tick + Present
        if (context.TotalTimeSeconds > 3600) context.ShouldExit = true; // honoured before the next frame
    }
}

// Composition root:
builder.UseFrameMiddleware(_ => new FrameScratchMiddleware());
```

**Built-in middleware in `src/`:**

| Middleware | Assembly | Behaviour around `next` |
|---|---|---|
| `ReloadPumpMiddleware` | `Aibou.Development` (registered by `AddDevelopmentHotReload`) | **Before `next`** it drains `IChangeSource`s, starts async `ContentManager.ReloadAsync` / `ReloadFromBytesAsync`, and calls `CommitReloads(onCommitted: IChangeSink.OnAssetChanged)`. It also notifies sinks of code (metadata-update) changes. All of this happens only when `HotReloadFeature.IsSupported`. Reloaded assets are therefore swapped in **before any subsystem ticks**. |
| `FrameProfilerMiddleware` | `Aibou.Core` (`Aibou.Core.Diagnostics`) | Measures elapsed time, managed allocations (`ManagedAllocatedBytes`) and GC counts around `next`, and emits an `Aibou.Frame` `Activity`. Used by `samples/Aibou.Samples.ReferenceApp` through `.UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))`. |
| `FrameRecordingMiddleware` | `Aibou.Core` (`Aibou.Core.Hosting`) | Calls `next`, then records the frame delta into a `FrameRecording`. |

> **Ordering tip:** register `FrameProfilerMiddleware` **first** so that it is outermost. Its measurement then includes the hot-reload pump and every other middleware.

### 4.2 Fixed-step vs. variable-step simulation

There is one shared clock per host: `Aibou.Core.Time.SimulationClock`. It is registered by default, or by `GameApplicationBuilder` from configuration. Variable-step code reads deltas. Fixed-step code consumes accumulator steps.

**`SimulationClock` defaults:** `FixedDeltaTime = 1/60`, `MaxDeltaTime = 0.1`, `MaxCatchUpSteps = 4`, `TimeScale = 1`, `SmoothingFactor = 0.1`, `IsPaused = false`.

`BeginFrame(rawDt, frameIndex)` is **de-duplicated per `frameIndex`**. Only the host's call has an effect; the later calls from `EntityWorld.Tick` and `GameClock.Advance` in the same frame are no-ops. When it runs:

1. `UnscaledDeltaTime = min(rawDt, MaxDeltaTime)`.
2. `DeltaTime = IsPaused ? 0 : UnscaledDeltaTime * TimeScale`.
3. The accumulator grows by `DeltaTime` and is **clamped to `FixedDeltaTime * MaxCatchUpSteps`**. Any excess is added to `DroppedFixedTime`, which prevents the "spiral of death".
4. `FixedInterpolationAlpha` is recomputed.

**The three delta clamps, outermost to innermost:**

| Layer | Clamp | Affects |
|---|---|---|
| `GameApplication.Run` | `Math.Min(delta, 0.25)` | Everything, including `WallClockDeltaTimeSeconds` and `NetworkDeltaTimeSeconds`. |
| `SimulationClock.MaxDeltaTime` | 0.1 s by default (`Aibou:MaxDeltaTimeSeconds`) | `UnscaledDeltaTime`, `DeltaTime`, and therefore simulation, render and animation deltas. |
| `SimulationClock.MaxCatchUpSteps` | 4 fixed steps by default | The fixed accumulator. Excess goes to `DroppedFixedTime`. |

**Fixed-step driver ownership.** Exactly one component drains the accumulator each frame:

| Configuration | Fixed-step driver | Where fixed work happens |
|---|---|---|
| `AddRuntime` only (no world) | `SceneStack` itself (`!HasFixedStepDriver`) | Inside `SceneStack.Tick` (-40): `while (TryConsumeFixedStep())` invokes `IGameScene.OnFixedUpdate` through the `-40` fixed callback. |
| `AddWorld*` (± `AddRuntime`) | `EntityWorld` (claims it with `TryClaimFixedStepDriver(this)` in `Initialize`) | Inside `EntityWorld.Tick` (-20). Each `TryConsumeFixedStep()` first runs **all** `AddFixedStepCallback` callbacks sorted by `order`, including `SceneStack`'s at -40. Then `StepFixed` runs `Actor.OnFixedTick` followed by the `FixedPhysics` systems. |
| `AddNetServer` / `AddNetClient` | `NetTickDriver` (-30 initializes before -20, so it wins the claim; it throws if another driver already exists) | Inside `NetTickDriver.Tick`, which uses its own accumulator fed by `NetworkDeltaTimeSeconds` and calls `world.StepFixed`. `EntityWorld`'s claim fails silently and it skips its own fixed loop. |

**Physics and animation timing:**

- `UsePhysics3D(world, physics)` registers `Character3DSystem` and `Physics3DSyncSystem` in `FixedPhysics`, and `Character3DInterpolationSystem` and `Physics3DTriggerSystem` in `PostPhysics`. `UsePhysics2D` registers `Physics2DSyncSystem` (`FixedPhysics`) and `Physics2DTriggerSystem` (`PostPhysics`). Physics therefore steps zero to `MaxCatchUpSteps` times per frame, at exactly `FixedDeltaTime`.
- `Character3DInterpolationSystem` reads **`world.Clock.FixedInterpolationAlpha`** after the fixed loop has run. It does not use `FrameContext.FixedInterpolationAlpha` (see [§6](#6-common-pitfalls--best-practices)).
- `AnimationSubsystem` is variable-step (once per frame) at -10, **after** `EntityWorld`.

### 4.3 `EntityWorld` phase ordering

`Aibou.World` is optional. When you add it (`AddWorld`, `AddWorld2D` or `AddWorldNonSpatial`), `EntityWorld` ticks at `ExecutionOrder = -20`. World systems implement:

```csharp
public interface IWorldSystem
{
    TickPhase Phase { get; }
    SystemAccessDescriptor? Access => null;   // opt-in to parallel scheduling
    void Execute(EntityWorld world, float deltaTime);
}

public enum TickPhase { PrePhysics = 0, FixedPhysics = 1, PostPhysics = 2, RenderSync = 3 }
```

**`EntityWorld.Initialize`** captures services and the `JobScheduler`, binds the shared `SimulationClock`, calls `TryClaimFixedStepDriver(this)`, and runs `IWorldFeature.Configure(EntityWorld, IAibouServiceProvider)` for every registered feature. `AddWorldRendering()` is one such feature.

**`EntityWorld.Tick(FrameContext)`** runs these steps:

| # | Step | Detail |
|---|---|---|
| 1 | `_clock.BeginFrame(...)` | De-duplicated no-op. `dt = clock.DeltaTime` (scaled, clamped, 0 when paused). |
| 2 | `CommitCommands()` | Applies commands queued with `EnqueueCommand(...)`. |
| 3 | Build plans | `EnsurePlansBuilt` creates one `SystemPhasePlan` per phase. |
| 4 | `Signals.Pump` | Delivers queued signals (`Actor.OnSignal`). |
| 5 | **`PrePhysics`** systems | Variable-step gameplay. |
| 6 | `Actor.OnTick(dt)` | Per-actor variable update. |
| 7 | Fixed loop *(driver only)* | `while (clock.TryConsumeFixedStep())`: fixed callbacks, then `StepFixed(fixedDt)`, which runs `Actor.OnFixedTick` followed by the **`FixedPhysics`** systems. |
| 8 | **`PostPhysics`** systems | Triggers, character interpolation, camera follow. |
| 9 | `PropagateSpatial()` | Computes world transforms from the hierarchy. |
| 10 | **`RenderSync`** systems | Copy world state into the renderer: `RenderSyncSystem` (3D, requires `UseDefault3DPasses`) and `Sprite2DRenderSystem` (2D, requires `SpriteBatch`). |
| 11 | `FlushPendingDespawns()` | Deferred `Despawn`: `Actor.OnDestroy`, signal disconnection, component `Removed` hooks. |
| 12 | Deferred reset | If `RequestReset()` was called, `Reset()` runs here, at the end of the tick. |

**Scheduling rules:**

- Within a phase, systems run in **registration order**. `SystemPhasePlan` parallelizes **contiguous** systems that declare `Access` (a `SystemAccessDescriptor`) through a job graph, but only when the `JobScheduler` has worker threads.
- `AddSystem` and `CommitCommands` **throw if called during a tick**. From inside systems, queue structural changes with `EnqueueCommand` or `Despawn`.
- `Actor.OnSpawn` runs **immediately** inside `SpawnActor`, not on the next frame.
- `EntityWorld.Shutdown()` cancels `WaitForCommandAsync` waiters and resets the world.

### 4.4 `RendererSubsystem` & `RenderGraph`

`RendererSubsystem` (`ExecutionOrder = 100`) is the last subsystem to tick, so it sees all gameplay, world and animation results for the frame.

**`Initialize`** builds the pass list:

- If `RendererOptions.UseDefault3DPasses` is `true` (the default), `DefaultRenderPassComposer.Compose` builds the standard recipe. Otherwise, if a `ClearColor` is set, a `BackBufferClearPass` is added.
- Every `IRenderPass` service registered with `AddRenderPass<TPass>(factory)`, `AddUiOverlay()` or `AddSpriteBatch(...)` is then appended as **not owned** by the graph.
- If initialization fails, the renderer rolls itself back by calling `Shutdown`.

**`Tick(FrameContext)`** (skipped if not initialized) runs these steps:

| # | Step |
|---|---|
| 1 | `Scene.ValidateFrameCapacities()`, then resolve screen views. Multiple views combined with portals throws. |
| 2 | `frameSlot = FrameIndex % 3` (`RendererResourceSet.FrameSlotCount = 3`). Bone, skin-cache and draw `FrameObjectUploader`s call `BeginFrame(slot)`, which resets their staging for that slot. |
| 3 | Content mesh uploads. Each frame is limited by `MaxContentUploadsPerFrame` (default 4), `ContentUploadTimeBudget` and `MaxContentUploadBytesPerFrame`. |
| 4 | `Camera.UpdateMatrices()`; `LightingFrameBuilder.Build`. |
| 5 | `IRhiDevice.BeginFrame()`. |
| 6 | Upload cluster-lighting buffers and lighting constants, then `FrameObjectUploader.PrepareFrameObjects(Scene)`, which streams per-object constants into the slot's upload ring. |
| 7 | `AcquireCommandList(Graphics)`. |
| 8 | `RenderGraph.BeginFrame()`. If passes changed, they are re-sorted by **`Stage` → `Order` → registration index**. |
| 9 | `ImportExternalTexture("BackBuffer")`. |
| 10 | `CompileAndExecute`, or with screen views: `BeforeViews` passes once, `PerView` passes × views, then `AfterViews` passes once. |
| 11 | `IRhiDevice.Submit(cmd)` → `EndFrame()` → **`Present(vsync: RendererOptions.VSync)`**. |
| 12 | `RendererMetrics.RecordFrame(...)`, including the frame's managed allocation bytes. |

**`RenderPassStage`** (`src/graphics/Aibou.Rendering/RenderGraph/`) has these values:

| `RenderPassStage` | Value | Standard passes, sorted by `Order` (`Scope` noted where not `PerView`) |
|---|---:|---|
| `Shadow` | 0 | `ScreenViewTargetClear` (`int.MinValue`), `SkyIblBake` (-10, BeforeViews), `SkinCache` (0, BeforeViews), `ShadowMap` (0), `BackBufferClear` (0), `LocalShadow` (5, BeforeViews), `ReflectiveShadowMap` (10, BeforeViews), `ProbeGiUpdate` (20, BeforeViews), `ClusterLightCull` (25) |
| `Geometry` | 100 | `HairShadow` (-2), **`DepthPrePass` (-1)**, `MainGeometry` (0), `Outline` (5), `VirtualizedGeometryPass` |
| `Lighting` | 200 | `AmbientOcclusion` (0), `AoBlur` (10), `IndirectComposite` (20), `RayTracedShadows` (21), `RayTracedReflections` (22), [hybrid reflection trace and resolve](rendering/hybrid-reflections.md) (23, instead of standalone RT reflections and SSR), `EdgeOutline` (25), `TransparentForward` (30) |
| `PostProcess` | 300 | `Ssr` (-60), `CustomPostProcess`/BeforeTemporal (-55), `Taa` (-50), `DepthOfField` (-40), `MotionBlur` (-30), `Bloom` (-20), `RetroPost` (-10), `RetroFeedbackHistory` (-9), `CustomPostProcess`/BeforeTonemapping (-5), `PostProcessPass` tonemap (-1), `CustomPostProcess`/AfterTonemapping (0), `Fxaa` (1), `IntegerUpscale` (10) |
| `Overlay` | 400 | `SpriteBatchPass` (stage `Overlay - 50` = **350**, so it sorts before every `Overlay` pass), `ScreenViewOutputClear` (-101, AfterViews), `ScreenViewComposite` (-100, AfterViews), **`UiOverlayPass` (0, AfterViews)** |

> **Note on naming:** there is no separate "depth pre-pass", "UI" or "present" stage. `DepthPrePass` is `Geometry` / `Order = -1`. UI is `Overlay` / `AfterViews`. Present is not a pass: it is the `IRhiDevice.Present` call at the end of `RendererSubsystem.Tick`.

`IRenderPass` members: `Name`, `Stage`, `Order => 0`, `Scope` (`PerView` = 0 by default, `BeforeViews` = 1, `AfterViews` = 2), `Setup(RenderGraphBuilder)`, `Execute(RenderGraphContext)`.

### 4.5 The frame arena & the 0 B/frame contract

There is **no `FrameArena` class**. The frame arena is an `Aibou.Core.Memory.LinearArena`, exposed as `FrameContext.FrameArena`. It is created in `AibouHostBuilder.Build()` as `new LinearArena(capacity, 64, budgets, MemoryDomain.UnmanagedArena)`.

| Aspect | Behaviour |
|---|---|
| Capacity | 8 MiB by default. Change it with `AibouHostBuilder.ConfigureFrameArena(nuint)`. The memory is unmanaged and counted against `MemoryBudgetTracker` (`ConfigureMemoryBudget` / `ConfigureMemoryProfile`). |
| Allocation | `AllocateRaw(nuint, alignment)`, `Allocate<T>(int count, bool zeroInit = false)` returning `Span<T>`, and `AllocateOne<T>(bool zeroInit)` returning `ref T`. `T : unmanaged`. These are pointer bumps that never touch the GC. |
| Exhaustion | Throws `OutOfMemoryException`. Watch `HighWaterMarkBytes` against `CapacityBytes`. |
| **Reset boundary** | `Reset()` (offset = 0) is the **first statement of `AibouHost.Tick`**, before `FrameIndex++`, the clock and all middleware. Memory from the arena is valid from the moment it is allocated until the start of the next `Tick`. |
| Release | `AibouHost.Dispose()` disposes the arena after every service has been disposed. |

**The steady-state 0 B/frame contract.** After warm-up, the engine itself allocates no managed memory per frame. The measured result is in [`evaluation.md`](evaluation.md): ReferenceApp, 0 B/frame steady state. The contract rests on these code facts:

- The middleware chain is compiled once in the `AibouHost` constructor, and `FrameContext` is a single reused instance.
- `AibouHost.ExecuteSubsystems` is annotated `[AllocationFree]`. Hot paths are annotated `[HotPath]`, `[FrameThreadOnly]` and `[ThreadAffine]`. The middleware `context` parameter is `[FrameScoped]`, meaning it must not be captured beyond the frame.
- Transient data goes in the `LinearArena`. GPU data goes through the triple-buffered `FrameObjectUploader` rings (`FrameSlotCount = 3`).
- The contract is verified continuously. `RendererMetrics.RecordFrame` records per-frame `GC.GetAllocatedBytesForCurrentThread` deltas, and `FrameProfilerMiddleware` records `ManagedAllocatedBytes`.

Gameplay code may still use the GC (see [`architecture.md`](architecture.md), *Managed Transient*). The contract covers the engine frame path.

---

## 5. Coming from Unity?

| Unity `MonoBehaviour` | Runs when | Idiomatic Aibou equivalent | Runs when (Aibou) |
|---|---|---|---|
| `Awake` | Instance created | Subsystem **constructor / factory** passed to `AddSubsystem`, or `IWorldFeature.Configure(world, services)` | `AibouHostBuilder.Build()` / `EntityWorld.Initialize` |
| `OnEnable` | Enabled | `IEngineSubsystem.Initialize(services)`; `IGameScene.OnEnter(services)` | `AibouHost.Start()`, in `ExecutionOrder` / on scene push |
| `Start` | Before the first `Update` | `IEngineSubsystem.Initialize`; `Actor.OnSpawn()` (immediately, inside `SpawnActor`) | `Start()` / spawn time |
| `FixedUpdate` | Per physics step | `IWorldSystem` with `Phase => TickPhase.FixedPhysics`; `Actor.OnFixedTick`; `IGameScene.OnFixedUpdate`; `SimulationClock.AddFixedStepCallback(cb, order)` | 0..`MaxCatchUpSteps` times per frame, inside the fixed-step driver |
| `Update` | Once per frame | `IEngineSubsystem.Tick(FrameContext)`; `IWorldSystem` in `TickPhase.PrePhysics`; `Actor.OnTick`; `IGameScene.OnUpdate` | Once per `AibouHost.Tick` |
| `LateUpdate` | After every `Update` | `IWorldSystem` in `TickPhase.PostPhysics` (follow cameras) or `TickPhase.RenderSync` (copying state to the renderer); or a subsystem with a higher `ExecutionOrder` (< 100) | After fixed steps / before the renderer |
| Script execution order | Project settings | `IEngineSubsystem.ExecutionOrder`, `AddPhase(..., HostPhaseOptions{Before, After})`, system registration order | Fixed at `Build()` |
| `OnPreRender` / `OnRenderObject` | Before or during camera render | `IRenderPass` at `Stage = Geometry`/`Lighting` with the chosen `Order`, registered with `AddRenderPass<T>` | Inside `RendererSubsystem.Tick` (100) |
| `OnRenderImage` | Post-processing | `IRenderPass` at `Stage = PostProcess` (for example a `CustomPostProcessPass` at BeforeTemporal / BeforeTonemapping / AfterTonemapping) | Inside the `RenderGraph` `PostProcess` stage |
| `OnGUI` | Immediate-mode UI | `AddUiOverlay()` (`UiOverlayPass`, `Overlay`, `AfterViews`) | Last group of passes before `Present` |
| `Application.Quit` / `OnApplicationQuit` | Quit request | Set `FrameContext.ShouldExit = true`; `IEngineSubsystem.Shutdown()` | Exit takes effect after the current frame completes; `Shutdown` runs in reverse order |
| `OnDisable` / `OnDestroy` | Disabled / destroyed | `Actor.OnDestroy` (deferred to `FlushPendingDespawns`); `IGameScene.OnExit`; component `Removed` hooks; `IDisposable.Dispose` for subsystems | End of `EntityWorld.Tick` / scene pop / `AibouHost.Dispose()` |
| `Time.deltaTime` / `Time.unscaledDeltaTime` / `Time.fixedDeltaTime` | — | `FrameContext.SimulationDeltaTimeSeconds` / `RenderDeltaTimeSeconds` / `FixedDeltaTimeSeconds`, or `GetDeltaTime(TimeDomain.*)` | Published in the frame prologue |
| `Time.timeScale` | — | `SimulationClock.TimeScale` (or `EntityWorld.TimeScale`), `IsPaused` | Applied in `SimulationClock.BeginFrame` |

---

## 6. Common pitfalls & best practices

| # | Rule | Why (code fact) |
|---|---|---|
| 1 | **Mutate `RenderScene` before order 100, ideally in a `TickPhase.RenderSync` world system** (as `RenderSyncSystem` does), never inside an `IRenderPass`. | `RendererSubsystem.Tick` validates capacities and calls `PrepareFrameObjects(Scene)` before the graph executes. Changes made during pass execution miss this frame's upload. |
| 2 | **Hot-reload commits happen at frame start only.** Let `ReloadPumpMiddleware` (before `next`) and `ContentManager.Tick` (-50) call `CommitReloads`. Do not swap assets mid-frame. | Both commit points run before gameplay (-40 onward) and before the renderer (100), so every system sees a consistent asset set for the whole frame. |
| 3 | **Never call `EntityWorld.AddSystem` or `CommitCommands` from inside a world tick.** Use `EnqueueCommand(...)`, `Despawn(...)` and `RequestReset()`. | These methods throw during a tick. Queued commands commit at the start of the next `EntityWorld.Tick`. Despawns and resets are deferred to the end of the current one. |
| 4 | **Let the clock clamp; do not clamp twice.** Tune `MaxDeltaTime` (`Aibou:MaxDeltaTimeSeconds`) and `MaxCatchUpSteps` rather than hand-rolling an accumulator. Monitor `DroppedFixedTime`. | `BeginFrame` already caps the frame delta and the accumulator (4 × `FixedDeltaTime`). A second accumulator would double-count. `Validate()` enforces `MaxDeltaTimeSeconds >= FixedDeltaTimeSeconds`. |
| 5 | **Read interpolation alpha from `SimulationClock.FixedInterpolationAlpha` *after* the fixed loop** (`PostPhysics` or later), not from `FrameContext.FixedInterpolationAlpha`. | `FrameContext`'s value is a snapshot taken in the frame prologue, before `TryConsumeFixedStep` drains the accumulator. `Character3DInterpolationSystem` reads `world.Clock.FixedInterpolationAlpha` for this reason. |
| 6 | **Only one fixed-step driver.** Do not drain `TryConsumeFixedStep()` from your own subsystem when a world or net driver exists. Check `HasFixedStepDriver` or `TryClaimFixedStepDriver(owner)`. | `NetTickDriver` throws if the driver is already claimed. `EntityWorld` silently skips its loop if it loses the claim. `SceneStack` drains the clock only when `!HasFixedStepDriver`. |
| 7 | **Do not rely on `WaitIdle` in your own `Shutdown`** to protect GPU resources owned by the renderer. Release your GPU resources in your own `Shutdown` or `Dispose`. | `RendererSubsystem` (100) shuts down first, because shutdown runs in reverse order. Its `Shutdown` begins with `IRhiDevice.WaitIdle()` before disposing the graph and resources. |
| 8 | **Always dispose the host or application** (`using var app = builder.Build();`). | `GameApplication.Run` does not call `Stop()`. Only `Dispose()` runs `Shutdown` (reverse) → provider dispose → arena free. Platform windows are destroyed only at provider dispose. |
| 9 | **Know what the host owns.** `AddSingleton(instance)` is *borrowed* and never disposed by the host. Factory registrations, including `AddSubsystem`, are host-owned and disposed in reverse construction order. | `AibouServiceProvider.Dispose` skips borrowed instances. Audio devices registered by `AddNullAudio` and its equivalents are borrowed. |
| 10 | **Never keep arena memory across frames**, and never capture the `FrameContext` in a lambda or field. | `LinearArena.Reset()` is the first statement of the next `Tick`. `FrameContext` is reused and its `context` parameter is `[FrameScoped]`. |
| 11 | **When you pass an explicit phase, pass an explicit order.** `AddSubsystem(factory, "Default")` ticks at **0**, not at your `ExecutionOrder` property. | The named-phase overload ignores the property; only the single-argument overload honours it. |
| 12 | **`ShouldExit` is not an abort.** The remaining subsystems of the current frame, including `Present`, still run. | `ExecuteSubsystems` does not check the flag. `RunFrames` and `GameApplication.Run` test it only between frames. |
| 13 | **Animation runs after the world.** For the current frame's pose in a world system, sample it manually or accept one frame of latency. | `AnimationSubsystem` (-10) ticks after `EntityWorld` (-20). The renderer (100) sees the current pose. |
| 14 | **Remember that subsystems are constructed at `Build()`.** Keep constructors cheap and side-effect free, and acquire devices and windows in `Initialize`. | `Build()` resolves every subsystem factory eagerly. `Initialize` runs in dependency-safe `ExecutionOrder`, with rollback on failure. |

---

### See also

- [Architecture & subsystem dependency diagram](architecture.md)
- [Evaluation & performance results](evaluation.md)
- `src/core/Aibou.Core/Hosting/AibouHost.cs` and `AibouHostBuilder.cs`
- `src/core/Aibou.Core/Time/SimulationClock.cs`
- `src/world/Aibou.World/EntityWorld.cs`
- `src/graphics/Aibou.Rendering/RendererSubsystem.cs` and `RenderGraph/RenderGraph.cs`
- `src/dev/Aibou.Development/ReloadPumpMiddleware.cs`
