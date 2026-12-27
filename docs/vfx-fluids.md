# GPU Visual Fluids in C# (`Aibou.VFX`)

`GpuVFXFluid` provides purely visual GPU-resident fluid effects authored fluently in C#
and executed with `[AibouShader]` compute shaders over double-buffered `GpuVFXGrid` storage.
It supports four visual fluid presets — **Smoke**, **Ink**, **Fire**, and **Ripples** — with
zero per-step managed allocations and no gameplay physics coupling.

## Scope and Layering

- Lives strictly in `Aibou.VFX` (`Aibou.Core`, `Aibou.Animation`, `Aibou.Shaders`, `Aibou.RHI`).
- Visual effects only: no rigid-body interaction, buoyancy forces on gameplay entities, or
  physics world coupling.
- Caller owns all compiled RHI compute/graphics pipelines (`VFXFluidPipelines`) and frame
  recording, matching `GpuParticlePool` and `VFXKernelStack`.
- Built directly on `GpuVFXGrid` (`Float4` cells, X fastest: `x + width * (y + height * z)`).

## Fluent C# Authoring

Build an immutable `VFXFluidDescriptor` once with `VFXFluidBuilder`:

```csharp
using System.Numerics;
using Aibou.VFX;

// Buoyant rising smoke with open-top outflow:
var smokeDesc = VFXFluidBuilder.Smoke(128, 128)
    .Boundary(VFXFluidBoundary.OpenTop)
    .Buoyancy(thermalLift: 24f, gravity: 1f)
    .Vorticity(2.0f)
    .PressureIterations(24)
    .Emit(VFXFluidEmitter.SmokeNozzle(
        new Vector3(0.5f, 0.12f, 0.5f),
        radius: 0.065f,
        velocity: new Vector3(4f, 45f, 0f),
        tint: new Vector3(0.88f, 0.90f, 0.95f),
        temperature: 1.5f,
        strength: 6.0f))
    .Build();

// Colliding cyan and magenta ink jets in a closed tank:
var inkDesc = VFXFluidBuilder.Ink(128, 128)
    .Boundary(VFXFluidBoundary.Closed)
    .Vorticity(2.8f)
    .Emit(VFXFluidEmitter.InkJet(new Vector3(0.22f, 0.44f, 0.5f), 0.055f, new Vector3(55f, 12f, 0f), new Vector3(0.05f, 0.92f, 1f)))
    .Emit(VFXFluidEmitter.InkJet(new Vector3(0.78f, 0.56f, 0.5f), 0.055f, new Vector3(-55f, -12f, 0f), new Vector3(1f, 0.12f, 0.65f)))
    .Build();

// Combusting fire plume with fuel -> heat + rising smoke:
var fireDesc = VFXFluidBuilder.Fire(128, 128)
    .Combustion(burnRate: 2.5f, ignitionTemperature: 0.2f, smokeYield: 0.85f, coolingRate: 1.2f)
    .Emit(VFXFluidEmitter.FireBurner(new Vector3(0.5f, 0.10f, 0.5f), 0.075f, new Vector3(0f, 40f, 0f)))
    .Build();

// 2D damped surface ripples (no pressure solve needed):
var ripplesDesc = VFXFluidBuilder.Ripples(128, 128)
    .Wave(speed: 36f, damping: 0.992f)
    .Build();
```

## Solver Architecture

### Incompressible Eulerian Fluids (Smoke, Ink, Fire)

Allocates three double-buffered `GpuVFXGrid` grids (`Field`, `Velocity`, `Pressure`) supporting
both 2D (`Depth == 1`) and 3D (`Depth > 1`):

1. **Splat (`VFXFluidShaders.Splat`)**: Injects authored continuous emitters and queued one-shot
   impulses (`AddImpulse`) as smooth Gaussians.
2. **Velocity Advection (`VFXFluidShaders.AdvectVelocity`)**: Semi-Lagrangian backtrace with
   velocity dissipation, thermal buoyancy / gravity, ambient wind, and vorticity confinement.
3. **Divergence (`VFXFluidShaders.Divergence`)**: Central-difference velocity divergence with
   pressure warm-start stored in `Pressure` (`X = pressure`, `Y = divergence`).
4. **Pressure Jacobi (`VFXFluidShaders.PressureJacobi`)**: Iterative Poisson relaxation
   (`PressureIterations` passes) with Neumann solid walls and Dirichlet `p = 0` on open edges.
5. **Projection (`VFXFluidShaders.Project`)**: Subtracts the pressure gradient and enforces
   no-penetration solid wall boundaries.
6. **Field Advection (`VFXFluidShaders.AdvectField`)**: Semi-Lagrangian advection of visual
   channels with per-kind dissipation and fire combustion/radiative cooling.

Field channel packing (`Float4`):

| Kind | `X` | `Y` | `Z` | `W` |
|---|---|---|---|---|
| `Smoke` | Tint R density | Tint G density | Tint B density | Temperature |
| `Ink` | Pigment R | Pigment G | Pigment B | Density / opacity |
| `Fire` | Fuel | Temperature | Smoke / soot | Ember glow |
| `Ripples` | Height `h(t)` | Previous `h(t-dt)` | Slope `dh/dx` | Slope `dh/dy` |

### 2D Surface Ripples (`VFXFluidKind.Ripples`)

Uses a single 2D `GpuVFXGrid` (`Field`, `Depth == 1`) with an 8-neighbor isotropic damped wave
equation (`VFXFluidShaders.RippleStep`) and CFL clamping (`c^2 * dt^2 <= 0.45`) for unconditional
stability. No velocity or pressure grids are allocated.

## Recording & Visualization

Compile caller-owned pipelines once per device using `ShaderPipelineFactory.CreateCompute` /
`CreateGraphics` with `VFXFluidShaders`:

```csharp
using var fluid = new GpuVFXFluid(device, ripplesDesc);
fluid.AddImpulse(VFXFluidEmitter.RippleDrop(new Vector2(0.5f, 0.5f), radius: 0.04f, amplitude: 1.2f));

// Per frame, on a graphics command list before binding render targets:
fluid.Step(cmd, in pipelines);

// Bind target, viewport and scissor, then visualize slice Z:
fluid.Draw(cmd, pipelines.Display, sliceZ: 0);
```

`GpuVFXFluid.Step` wraps every compute pass in `GpuVFXGrid.BeginWrite(cmd)` / `EndWrite(cmd)`,
leaving `Field.Current`, `Velocity.Current`, and `Pressure.Current` in
`RHIResourceState.ShaderResource` for immediate sampling by `Draw` or custom renderers.

### World-space 3D volume rendering

Fluids with `Depth > 1` can be raymarched through an explicit world-space axis-aligned
bounding box. The volume path samples the 3D field, applies Beer-Lambert extinction,
directional sun scattering with a one-tap directional self-shadow, and fire emission.
When the render graph provides `NormalDepth`, the raymarch is terminated softly at
opaque scene geometry. 2D fluids and slice inspection continue to use `Display` and
`GpuVFXFluid.Draw`.

```csharp
var volumePipeline = ShaderPipelineFactory.CreateGraphics(device, compiler,
    VFXFluidShaders.Volume, VFXFluidShaders.VolumePass, state => state with
    {
        ColorTargetFormats = [RHIFormat.R16G16B16A16_Float],
        DepthMode = RHIDepthMode.ReadOnlyLessEqual,
        CullMode = RHICullMode.None,
        BlendMode = RHIBlendMode.PremultipliedAlpha
    });

var pipelines = new VFXFluidPipelines
{
    Splat = splat, AdvectVelocity = advectVelocity, Divergence = divergence,
    PressureJacobi = pressure, Project = project, AdvectField = advectField,
    Volume = volumePipeline
};
pass.AddFluidVolume(fluid, pipelines,
    boundsMin: new Vector3(-2f, 0f, -2f),
    boundsMax: new Vector3(2f, 5f, 2f),
    stepCount: 64);
```

The bounds must be finite with positive extent on each axis, and raymarch steps
must be between 8 and 128. `GpuVFXFluid.DrawVolume` exposes the same rendering
path for callers managing their own command recording. Pipeline handles remain
caller-owned unless wrapped in a `GpuVFXEffect` configured to own them.

## Verification & Creative Captures

- **Offline unit tests** (`tests/Aibou.UnitTests/VFXFluidTests.cs`): fluent presets, validation,
  shared pipeline lifetime, material factor extraction, volume bounds/step validation,
  command-list barrier/dispatch ordering, zero-allocation stepping, and offline DXIL + SPIR-V
  compilation of the `[AibouShader]` modules.
- **Paired GPU tests** (`tests/Aibou.IntegrationTests/FluidComputeGpuTests.cs`): D3D12 & Vulkan
  readback assertions for smoke buoyancy/divergence, ink color mixing, fire combustion/cooling,
  and radial ripple propagation, with Vulkan validation (`ValidationErrorCount == 0`) and
  optional PNG captures when `AIBOU_CREATIVE_CAPTURES` is set (`fluid-{smoke|ink|fire|ripples}-{d3d12|vulkan}.png`).
