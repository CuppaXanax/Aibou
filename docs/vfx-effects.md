# Authoring particle effects in C#

Use a fluent effect for scheduling, forces, event routing and live controls.
Use `[AibouVFX]` for a per-slot function that must also execute on the GPU.
Both work with the same 64-byte `VFXParticle` state.
For GPU-resident visual fluids (smoke, ink, fire, and ripples), see [GPU Visual Fluids](vfx-fluids.md).

## Ribbons, lit mesh particles and scalability

`VFXRenderPass` can register reusable `VFXRibbonRenderer` and
`VFXMeshParticleRenderer` instances in addition to sprite pools and fluids.
Create the ribbon shader pipeline with `VFXShaders.Ribbons` /
`VFXShaders.RibbonPass`, and the indexed mesh pipeline with
`VFXShaders.LitMeshParticles` / `VFXShaders.LitMeshParticlePass`; both pipelines
must target the renderer's single-sample HDR color format and use premultiplied
alpha blending. `GpuVFXMesh` uploads indexed triangle geometry as structured
buffers. Mesh particles read `GpuParticlePool` state directly and take their

Use `RegisterParticles`, `RegisterFluid`, `RegisterRibbon`,
`RegisterMeshParticles`, or `RegisterRouter` when registrations need a
shorter lifetime than the pass; disposing the returned handle unregisters
that individual entry. The matching `Remove*` methods remove all entries for
the supplied resource, and `Clear()` removes everything. `GpuVFXEffect` is an
optional owner for dynamic effects: add resources and pipelines to it, then
dispose it after recorded GPU work completes. It unregisters first, disposes
its owned GPU resources, and by default destroys its owned pipelines. GPU
resources registered with an effect (particle pools, fluids, meshes, renderers,
and routers) are exclusively owned and must not be shared with another owner.
Pipelines are exclusive by default for backward compatibility; pass
`ownsPipelines: false` when using cached/shared pipelines. In shared mode,
disposing an effect unregisters it and disposes its effect resources but never
destroys those pipelines. Their cache or other external owner must keep them
alive until all effects and recorded GPU work have finished.

The pass binds the graph's `SceneDepth` (or `Depth`) target alongside HDR
color when available, so opaque geometry occludes VFX. Configure sprite,
ribbon, and lit-mesh pipelines with the graph's depth format and
`RHIDepthMode.ReadOnlyLessEqual`; custom graphs without a depth target still
render without depth testing.

Sprite and ribbon registrations accept an optional caller-owned sampled
texture. The generated shaders use linear filtering when one is supplied;
untextured sprites retain their procedural soft circle and untextured ribbons
retain their vertex color (white texture fallback). Mesh particles read `GpuParticlePool` state directly and take their
position, velocity alignment, spin, size and tint from each particle. The mesh
renderer exposes shared metallic/roughness factors and consumes the standard
PBR factors from `AibouMaterial` or a render-side `MaterialInstance`. For an
`AibouMaterial`, resolve its optional base-color texture through the content
manager and provide the resulting RHI texture handle:

```csharp
meshRenderer.SetMaterial(material, resolvedBaseColorTexture);
pass.AddMeshParticles(pool, mesh, meshRenderer, meshPipeline);
```

The shader multiplies the particle tint by base color and the optional texture,
then applies metallic, roughness, and emissive factors. Without a texture it
uses white, preserving vertex/particle color behavior.

For a 3D fluid (`Depth > 1`), compile `VFXFluidShaders.Volume` /
`VFXFluidShaders.VolumePass` and register it with world-space AABB bounds using
`AddFluidVolume` or `RegisterFluidVolume`; the pass uses scene lighting and
`NormalDepth` when available. Continue using `AddFluid` and `GpuVFXFluid.Draw`
for 2D slice display and diagnostic inspection.

Ribbons consume ordered `RibbonTrail` points (including points sourced from a
history ring buffer). Set `UvTileLength` for distance-based UV tiling,
`WidthOverLifetime` for taper, and `ColorOverLifetime` or
`FadeAlphaOverLifetime` for fades. Interior joins use a capped miter to reduce
gaps and spikes. `VFXEmitterScalability` can be attached to each pass
registration: its bounding sphere is tested against the active camera and
`MaxDrawDistance`; selected LOD bands scale pool particle budgets and ribbon
segment step. Standalone CPU emitters can apply a selected tier's continuous
emission multiplier through `Step(deltaTime, emissionRateScale)`.

The pass snapshots the scene sun, ambient ground/IBL approximation, and the
first four active point lights for ribbon and mesh shading. CPU emitters and
effects support deterministic `Warmup(seconds, fixedStep)`, `Reset(seed)` and
`ScrubTo(targetTime)` replay. Sprite, ribbon and mesh renderers receive the
same scene light snapshot. To enable GPU screen-space collision, compile
`VFXShaders.SceneDepthCollision` as a compute pipeline and register it alongside
the simulation pipeline:

```csharp
var collision = ShaderPipelineFactory.CreateCompute(device, compiler,
    VFXShaders.SceneDepthCollision, VFXShaders.SceneDepthCollisionPass);
pass.AddParticles(pool, simulation, sprites,
    depthCollision: collision,
    collision: new VFXDepthCollisionSettings
    {
        Restitution = 0.55f,
        Friction = 0.15f,
        SurfaceThickness = 0.02f
    });
```

The pass binds the active view's `NormalDepth` texture automatically when
available; enable the renderer depth pre-pass. Collision is screen-space and
only responds to surfaces represented in that view's depth buffer. If no
`NormalDepth` resource exists, the optional collision stage is skipped.

## One function, two execution targets

Reference `Aibou.VFX` and the same shader generator analyzer used for
`[AibouShader]`. Declare a top-level static partial class with a unique module
name. The generator supplies the compute entry, slot bounds, resource bindings,
shader registry entry and CPU delegate. Write only the particle math:

```csharp
using Aibou.Shaders;
using Aibou.VFX;

[AibouVFX("FireflyDrift")]
internal static partial class FireflyDrift
{
    private static VFXPoint Update(VFXPoint p, VFXFrame frame, uint slot)
    {
        if (p.Alive == 0u) { return p; }
        p.Age = p.Age + frame.DeltaTime;
        if (p.Age >= p.Lifetime) { p.Alive = 0u; return p; }
        float phase = frame.Time * frame.Control0.w + (float)slot;
        Float3 drift = new Float3(ShaderMath.Cos(phase), ShaderMath.Sin(phase), 0f);
        p.Position = p.Position + (p.Velocity + drift * frame.Control0.xyz) * frame.DeltaTime;
        return p;
    }
}
```

To use the kernel in a CPU emitter:

```csharp
var builder = new VFXEffectBuilder();
var controls = builder.Parameter(new VFXFrame { Control0 = new Float4(1, 1, 0, 2) });
var flies = builder.Emitter("flies", e => e.Rate(20).Lifetime(2, 4)
    .Speed(0, 0).Integrate(FireflyDrift.Kernel, controls)).Build();
var instance = new VFXEffectInstance(flies);
instance.Step(1f / 60f);
```

`Integrate` replaces aging, velocity integration and rotation, not emission
or event routing. Curves sample the starting age and update modules run before
the kernel; death and floor response follow it. The runtime supplies `Time`,
`DeltaTime` and `Count`. Slots compact on death, so `slot` is not a permanent ID.

For a fixed array, call `FireflyDrift.Kernel.Run(particles, frame)` or record
the following with `Aibou.Rendering.Shaders` and `Aibou.RHI`:

```csharp
// Once, with an initialized VFXParticle[] and the device's shader compiler:
var pool = new GpuParticlePool(device, particles);
var simulate = ShaderPipelineFactory.CreateCompute(device, compiler,
    FireflyDrift.Module, FireflyDrift.Pass);
var draw = ShaderPipelineFactory.CreateGraphics(device, compiler,
    VFXShaders.Sprites, VFXShaders.SpritePass, state => state with
    {
        ColorTargetFormats = [device.BackBufferFormat],
        DepthMode = RHIDepthMode.Disabled, CullMode = RHICullMode.None,
        BlendMode = RHIBlendMode.PremultipliedAlpha
    });

// Per frame, on a graphics command list before binding render targets:
pool.Dispatch(cmd, simulate, frame);
// Bind the matching target, viewport and scissor, then:
pool.DrawSprites(cmd, draw, viewProjection, width, height, aspect: 1.5f);
```

The GPU path processes **all** fixed slots, including inactive ones, so a
birth kernel can recycle them. To author the same ordered stages for both
targets, build a stack once and bind caller-owned pipelines from a cache:

```csharp
var stages = new VFXKernelStack()
    .Then(birthKernel)
    .Then(FireflyDrift.Kernel, substeps: 4)
    .Bind(kernel => pipelines[kernel]);

// Choose one per simulation step:
stages.Run(particles, frame);       // CPU; Bind is optional
stages.Dispatch(cmd, pool, frame);  // GPU; no readback
```

Each stage receives the same frame interval, subdivided evenly across its
own substeps. An optional `controls: static (input, step) => ...` callback
returns the frame for each substep; it runs on the host, not per particle.
Supply time and step explicitly. Sprite size is pixel
diameter; `aspect` stretches the rotated local X axis. After GPU completion,
dispose the pool and destroy both caller-owned pipelines. See `SparkBirth`
and `VFXKernelGpuTests` for a complete spawn/update/draw and CPU comparison.
The fixed-slot GPU path does not automatically port arbitrary delegates,
compact slots, or run CPU event routes. Each kernel can only access its own
slot and the uniform frame, using the `[AibouShader]` language subset.

## GPU-resident event routing and child spawning

Use `GpuParticlePool.CreateEventRouter()` (or `new GpuParticleEventRouterBuilder()`)
to detect birth (`Spawn`), `Death`, and horizontal floor `Collision` transitions on
source `GpuParticlePool`s and spawn child particles into target `GpuParticlePool`s
entirely on the GPU via `DispatchIndirect`, with zero CPU readback.

```csharp
var eventPipelines = GpuParticleEventPipelines.Bind((m, p) =>
    ShaderPipelineFactory.CreateCompute(device, compiler, m, p));

using var events = parentPool.CreateEventRouter()
    .Budget(maxEvents: 128, maxSpawns: 256)
    .Floor(height: 0f)
    .On(VFXParticleEventKind.Spawn, trailPool, r => r
        .Count(1).Lifetime(0.4f, 0.8f).Color(new Vector4(0.2f, 0.9f, 1f, 1f)))
    .On(VFXParticleEventKind.Collision, sparkPool, r => r
        .Count(3).Lifetime(0.2f, 0.5f).Speed(1f, 3f).InheritVelocity(0.5f))
    .On(VFXParticleEventKind.Death, emberPool, count: 2, inheritVelocity: 0.25f)
    .Build(device, eventPipelines);

// Frame 1 (captureBeforeSim snapshots pre-existing alive parent slots on GPU):
events.Step(cmd, c => parentStack.Dispatch(c, parentPool, frame), frame, captureBeforeSim: true);
// Subsequent frames (Generate updates snapshots automatically):
events.Step(cmd, c => parentStack.Dispatch(c, parentPool, frame), frame);
```

- All six stages (`EventReset`, `EventCapture`, `EventGenerate`, `EventCollectFree`,
  `EventPrepareDispatch`, `EventSpawn`) are standalone `[AibouShader]` compute modules
  exposed on `VFXShaders`. Caller owns pipeline lifetime (`eventPipelines.Destroy(device)`).
- Events beyond `MaxEvents` are discarded and counted in `droppedEvents`. Child spawns
  beyond `MaxSpawns` or available inactive (`Alive == 0`) slots in the target pool are
  discarded and counted in `droppedSpawns` without overwriting live particles.
  A burst reserves its tickets in one operation and loops only over granted slots.
  `MaxEvents` is limited to 65,535 groups of 64 events; each route's burst count
  times `MaxEvents` must fit the 32-bit per-step spawn counter.
- **Debug ABI**: `router.Counters` is a `StructuredBuffer<uint>` exposed in
  `RHIResourceState.ShaderResource` immediately after `Route`/`Step`. Its first four
  `uint` words are `[eventCount, droppedEvents, spawnedCount, droppedSpawns]` (also
  mapped by `GpuParticleEventCounters`), followed by cumulative totals in words `4..7`.
  All target `GpuParticlePool.Buffer` handles also finish in `RHIResourceState.ShaderResource`
  for immediate `DrawSprites` or custom rendering.

## CPU data sources, vector grids and debug slices

Use `Data<T>` for a reference such as a spline, mesh sampler, gameplay query
or vector field. Its factory runs once per effect instance. A spawn/update
module reads `c.Get(handle)`; `instance.Bind(handle, replacement)` switches
sources between steps. The caller owns their lifetime. `Reset()` preserves
bindings and does not rewind external data.

```csharp
var builder = new VFXEffectBuilder().FixedStep(1f / 60);
var wind = builder.Data(static () =>
    new VFXVectorGrid(33, 33, 1, new Vector3(-4, -4, 0), 0.25f));
var effect = builder.Emitter("dust", e => e.Rate(50).Lifetime(2, 2)
    .Speed(0.5f, 1).Accelerate(wind)).Build();
var instance = new VFXEffectInstance(effect);
var grid = instance.Get(wind);
grid.Step(0, static (_, x, y, z, dt) => new Vector3(16 - y, x - 16, 0) / 16f);
var rgba = new byte[256 * 256 * 4];

// Once per fixed tick; the grid does not advance implicitly.
grid.Step(1f / 60, static (g, x, y, z, dt) => g[x, y, z] * (1 - 0.1f * dt));
instance.Step(1f / 60);
VFXDebugView.DrawSlice(grid, 0, 1f, instance.GetEmitter("dust").ActiveParticles,
    rgba, 256, 256);
```

`Accelerate` accepts any `IVFXField<Vector3>` data source. Grid coordinates
start at `Origin`, with `Spacing` world units between samples. Sampling clamps
to the edges; depth one gives a field constant along Z. Each grid step reads
the previous cells and swaps buffers only after the entire update succeeds.
Keep coordinates in sync with the particle world when rebasing.

The optional debug image is tightly packed RGBA8, +Y up. XYZ maps to RGB:
zero is gray (96), negative range is black and positive range is 192 per
channel. White-to-orange dots show live particles from young to old on the
nearest Z slice. A depth-one grid projects all particles onto XY. Supply your
own texture upload or PNG writer. No GPU readback or editor is required.

## GPU-resident diagnostics

For a render-time view of resources already on the GPU, create the two graphics
pipelines from `VFXShaders.DiagnosticsBackground` and
`VFXShaders.DiagnosticsParticles`. `VFXDiagnosticsGpu.Draw` consumes raw SRV
handles, so the grid and four-word event-counter buffer can come from any
producer; the particle handle can be `GpuParticlePool.Buffer`:

```csharp
var background = ShaderPipelineFactory.CreateGraphics(device, compiler,
    VFXShaders.DiagnosticsBackground, VFXShaders.DiagnosticsBackgroundPass,
    state => state with
    {
        ColorTargetFormats = [targetFormat],
        DepthMode = RHIDepthMode.Disabled,
        CullMode = RHICullMode.None
    });
var particles = ShaderPipelineFactory.CreateGraphics(device, compiler,
    VFXShaders.DiagnosticsParticles, VFXShaders.DiagnosticsParticlesPass,
    state => state with
    {
        ColorTargetFormats = [targetFormat],
        DepthMode = RHIDepthMode.Disabled,
        CullMode = RHICullMode.None,
        BlendMode = RHIBlendMode.PremultipliedAlpha
    });

// Bind the target, matching viewport/scissor, and transition inputs to ShaderResource.
VFXDiagnosticsGpu.Draw(cmd, background, particles, gridSrv, pool.Buffer, eventCountersSrv,
    new VFXDiagnosticsGpuView(
        width, height, gridWidth, gridHeight, gridDepth, slice, pool.Count,
        gridOrigin, gridSpacing, valueRange, eventCapacity, spawnCapacity));
```

The grid is a tightly indexed `StructuredBuffer<Float4>` with X varying fastest;
the supplied origin and spacing map particle world positions into its cells.
The particle buffer uses the 64-byte `VFXParticle` layout. The event buffer is a
`StructuredBuffer<uint>` whose first four words are `[eventCount, droppedEvents,
spawnedCount, droppedSpawns]`. The left three quarters of the view show the
selected XY slice, with live particles overlaid as orange markers. The right
quarter shows event count, dropped events, spawned count and dropped spawns
from top to bottom; overflow bars are red/orange. Rendering samples these SRVs
directly and performs no CPU readback. The caller owns resource transitions,
buffers, pipelines and target lifetime.

## 2D/3D compute grids (`[AibouGrid]`)

Use `[AibouGrid]` for a per-cell 2D (`Depth == 1`) or 3D ping-pong compute
kernel that runs on both CPU and GPU from one C# function. Each cell stores
one `Float4`, laid out with X fastest (`(z * Height + y) * Width + x`).
The generator supplies the compute entry, bounds checks, `Read(x, y, z)`
(clamped cell fetch), `Sample(Float3)` (clamped trilinear/bilinear fetch in
cell coordinates), resource bindings and CPU kernel:

```csharp
using Aibou.Shaders;
using Aibou.VFX;

[AibouGrid("HeatAdvect")]
internal static partial class HeatAdvect
{
    private static Float4 Update(Int3 cell, VFXGridFrame frame)
    {
        Float3 pos = new Float3((float)cell.x, (float)cell.y, (float)cell.z);
        return Sample(pos - frame.Control0.xyz * frame.DeltaTime);
    }
}
```

Use `VFXGrid` on the CPU and `GpuVFXGrid` on the GPU. Both support multi-step
execution and shared multi-stage pipelines via `VFXGridKernelStack`:

```csharp
var cpu = new VFXGrid(width, height, depth, initial);
using var gpu = new GpuVFXGrid(device, width, height, depth, initial);
var stack = new VFXGridKernelStack()
    .Then(VFXShaders.GridDiffusionKernel, substeps: 3)
    .Then(HeatAdvect.Kernel, substeps: 2)
    .Bind(kernel => pipelines[kernel]);

stack.Run(cpu, frame);            // CPU; zero-allocation ping-pong
stack.Dispatch(cmd, gpu, frame);  // GPU; no readback
```

For custom compute passes sharing a `GpuVFXGrid` (such as fluid solvers or
debug visualizers), `Current` and `Next` are `RHIResourceState.ShaderResource`
buffers outside writes. Call `BeginWrite(cmd)` to transition `Next` to
`UnorderedAccess` while reading `Current`, record your dispatch, then call
`EndWrite(cmd)` to transition `Next` back to `ShaderResource` and swap
`Current` with `Next`. See `GridComputeGpuTests` for paired CPU/GPU validation.

## GPU data interfaces

For a live `GpuVFXGrid`, call `grid.Bind(cmd, origin, spacing, 1, 0, 0, 2)`
inside the particle resource callback after dispatching simulation. This binds the
latest ping-pong buffer directly with the same metadata as an uploaded `GpuVFXGrid3D`.

For custom GPU-only stages, author the compute shader in C# with `[AibouShader]`
and declare the resources it consumes with `ShaderBinding`. `Aibou.VFX` only
depends on the RHI and shader contracts; it has no `Aibou.Rendering` dependency.
`GpuParticlePool.Dispatch` binds the resident particle UAV and frame constants,
then its optional callback binds caller-selected data interfaces before dispatch.
`BindReadOnly` exposes the particle buffer as an SRV after a simulation dispatch.

`VFXGrid3D` uploads tightly packed `Float4` data as a structured-buffer SRV.
The layout is `(z * height + y) * width + x` (X fastest); its CPU `Sample`
method and the shader-side trilinear lookup clamp to the same edge samples.
`GpuVFXGrid3D.Bind` sets both the SRV and `VFXGrid3DInfo` constants. `GpuVFXMesh`
uploads indexed triangle vertices and indices as read-only structured buffers,
and binds vertex/index counts through `VFXMeshInfo`.
Color and depth textures remain caller-owned RHI textures and can be attached
with `VFXTextureBindings`. The shader chooses the matching resource type and
slot, for example `GpuTexture2D<Float4>` or `GpuDepthTexture2D`.

```csharp
using var grid = field.Upload(device);
using var mesh = new GpuVFXMesh(device, vertices, triangleIndices);
pool.Dispatch(commands, customComputePipeline, frame, bindResources: cmd =>
{
    grid.Bind(cmd, bufferGroup: 1, bufferSlot: 0, constantsGroup: 0, constantsSlot: 2);
    VFXTextureBindings.BindTexture2D(cmd, 1, 1, colorTexture);
    VFXTextureBindings.BindDepthTexture2D(cmd, 1, 2, depthTexture);
    mesh.Bind(cmd, group: 1, vertexSlot: 3, indexSlot: 4, constantsGroup: 2, constantsSlot: 1);
});
```

`VFXShaders.DataInterfaceProbe` is a pure-C# reference compute stage that
samples a 3D field, color texture, depth texture, and indexed mesh into each
particle slot. `DataInterfaceGpuTests` verifies known-input GPU readbacks on
D3D12 and Vulkan; its source is also an example of explicit shader bindings.
Destroy caller-owned pipelines and textures only after submitted work completes.

## Multi-emitter effects

Build once, then instantiate once per source. This example turns falling sparks
into smaller embers at their actual bounce locations. The game can change the
wind on one instance without rebuilding the effect or touching other instances.

```csharp
using System.Numerics;
using Aibou.Animation.Curves;
using Aibou.VFX;

var fade = new FloatCurve();
fade.AddKey(0, 1);
fade.AddKey(1, 0);

var builder = new VFXEffectBuilder()
    .FixedStep(1f / 60, maxSteps: 8)
    .Budget(maxSpawns: 128, maxEvents: 64);
var wind = builder.Parameter(Vector3.Zero);
var intensity = builder.Parameter(40f);
var heat = builder.Parameter(new Vector4(1, 0.4f, 0.1f, 1));

VFXEffect sparks = builder
    .Emitter("jet", e => e.Capacity(256).Rate(intensity).Burst(12)
        .Shape(VFXEmitterShape.Cone, Vector3.One, coneAngle: 0.4f)
        .Speed(2, 4).Lifetime(1.2f, 1.8f).Size(0.04f, 0.09f, fade)
        .Spawn((ref VFXParticle p, in VFXModuleContext c) => p.Color = c.Get(heat))
        .Accelerate(new Vector3(0, -10, 0)).Accelerate(wind).Drag(0.3f)
        .Floor(0, restitution: 0.25f)
        .On(VFXParticleEventKind.Collision, "ember", count: 3, inheritVelocity: 0.5f))
    .Emitter("ember", e => e.Capacity(512).Speed(0.1f, 0.5f)
        .Lifetime(0.2f, 0.6f).Size(0.02f, 0.05f, fade)
        .Color(new Vector4(1, 0.2f, 0.05f, 1))
        .Spawn(static (ref VFXParticle p, in VFXModuleContext c) =>
        {
            p.Velocity.Y = MathF.Abs(p.Velocity.Y);
            p.AngularVelocity = 8 * c.NextFloat();
        })
        .Update(static (ref VFXParticle p, in VFXModuleContext c) =>
            p.Color.W = 1 - p.NormalizedAge))
    .Build();

var system = new VFXSystem();
var fountain = system.AddEffect(sparks, seed: 42);
fountain.GetEmitter("jet").Position = Vector3.UnitY;

// Each frame, before reading emitter.ActiveParticles for rendering:
fountain.Set(wind, new Vector3(0.8f, 0, 0));
system.Step(1f / 60);
```

## Execution contract

- New stacks are world-space, with zero gravity and no automatic emission
  unless given a rate or burst. By default bursts repeat on the descriptor's
  five-second cycle. Use `.Duration(1)` for one second of non-looping emission.
  Turning off `IsPlaying` stops incoming spawns but existing particles still age.
- `Build()` snapshots curves, bursts and module order. Parameters are typed
  handles, not names. Keep handles from the same builder; each instance has
  independent unmanaged values. Delegates are shared, so avoid captured mutable
  state. Only construction allocates in the runtime; custom code and observers
  are responsible for their own allocations and deterministic behavior.
- Each tick visits emitters in declaration order. Existing particles age,
  expire, sample size/color curves, then run update modules (including forces)
  in order **before** motion and floor response. Set `Alive = 0` during update
  to trigger death immediately. New particles run spawn modules after shape,
  size, color and inherited velocity initialization; clearing `Alive` here
  cancels the spawn without events but consumes its reserved budget.
- Spawn, collision and death routes queue requests in order. After every
  emitter has stepped, the queue drains breadth-first, including newly routed
  events. `c.Source` exposes the triggering event only during routed spawn.
  Each route consumes a slot for the whole tick, so cycles cannot recurse or
  run forever. Normal emission gets first access to the shared spawn budget.
  Requests beyond the event budget and particles beyond spawn/pool limits
  are discarded, not delayed; see `DroppedEvents` and `DroppedSpawns`.
- Step **either** the system **or** a standalone `new VFXEffectInstance(sparks)`,
  not both. Excess whole steps above `maxSteps` are discarded; fractional time
  carries forward. `Reset()` rewinds time, pools and seeds, not live parameters
  or transforms. For replay, supply the same inputs at the same ticks.
  Do not modify registration, pools or descriptors from callbacks.
- This stack runs C# on the CPU; it does not translate delegates to shaders.
  `Emitters` exposes ordinary `ParticleEmitter` pools for consumers. Use
  `system.RemoveEffect(fountain)` to unregister one instance.
