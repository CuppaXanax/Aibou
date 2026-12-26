# Authoring in C#: kernels and recipes

In ClayFace, the mouse should grab the spot you can see, even after you stretch
the nose. The [picker](../demos/Aibou.ClayFace/Toy.cs) calls `Face.Trace` once
on the CPU. The [shader](../demos/Aibou.ClayFace/Face.cs) calls the same method
for each pixel on the GPU. Both evaluate the deformed surface. There is no
second picking mesh to maintain and no need to wait for a depth readback.

That is a useful test for a new authoring API: **which rule would otherwise
have to be written twice?**

## Choose where the code runs

| Task | Entry point | Execution |
| --- | --- | --- |
| Write a graphics or compute stage | `[AibouShader]` | Generated GPU program; ordinary math helpers can also run in C# |
| Update one particle | `[AibouVfx]` | CPU delegate or GPU compute over particle slots |
| Update one cell from its neighbors | `[AibouGrid]` | CPU or GPU over separate input and output grids |
| Order stages and set controls | `VfxKernelStack`, `VfxGridKernelStack` | Host schedules CPU work or records GPU dispatches |
| Configure smoke, ink, fire or ripples | `VfxFluidBuilder` | Host builds a recipe; GPU runs the visual solver |
| Shape terrain and scatter plants | `TerrainRecipe` | Host builds tiles; a deformation provider drives wind |
| Describe a shoreline | `WaterSurface` | Host builds tiles and samples waves; GPU displaces and shades them |

An **attribute** selects a supported C# kernel shape. A **fluent recipe**
describes what to run and in which order. Chaining methods does not turn
arbitrary delegates into shaders.

For example, move a field at a velocity supplied in cells per second:

```csharp
using Aibou.Shaders;
using Aibou.Vfx;

[AibouGrid("DriftingMist")]
internal static partial class DriftingMist
{
    private static Float4 Update(Int3 cell, VfxGridFrame frame)
    {
        Float3 here = new Float3((float)cell.x, (float)cell.y, (float)cell.z);
        return Sample(here - frame.Control0.xyz * frame.DeltaTime);
    }
}
```

`Sample` reads the previous grid with clamped interpolation. The generator
supplies the destination write, bounds check and bindings. Build the recipe
once; the pipeline cache, grids and command list belong to the caller:

```csharp
var mist = new VfxGridKernelStack()
    .Then(DriftingMist.Kernel)
    .Then(VfxShaders.GridDiffusionKernel, substeps: 2, controls: static (step, _) =>
    {
        step.Control0 = new Float4(0.4f, 0.01f, 0, 0); // diffusion and decay, not velocity
        return step;
    })
    .Bind(kernel => pipelines[kernel]);

// Choose one path per step.
mist.Run(cpuGrid, frame);                // CPU preview or reference
mist.Dispatch(commands, gpuGrid, frame); // GPU simulation
```

Use small, known inputs to compare the two paths within a numerical tolerance.
Sharing source does not guarantee identical floating-point results. For live
effects, bind the latest GPU grid directly to the next stage. A CPU preview
does not need to mirror every frame of the running simulation.

See [particles and grids](vfx-effects.md), [fluid recipes](vfx-fluids.md),
[memory budgets](vfx-memory.md) and [terrain and water](rendering/r9.md).

## Where this could help next

These are proposals, not additional attributes or shipped asset formats.

| Candidate | Rule worth sharing | First useful check |
| --- | --- | --- |
| Procedural texture assets | A coordinate-to-color function for offline baking and live material previews | Sample the same texel centers, color space and wrap mode in both outputs |
| Vertex deformation | A time-dependent bend or squash for rendering, CPU picking and bounds | Sweep a full cycle; every displaced vertex must stay inside the culling bounds |
| Vector brush presets | A pressure-to-width and opacity curve for stroke previews and export | Replay one recorded stroke at two export resolutions |
| Audio effect chains | A typed recipe for ordering existing DSP effects and exposing parameters | Render an impulse offline and through the mixer with the same sample rate |

Start with a recipe when the work is composition. Audio, for example, benefits
from validated routing without moving a latency-sensitive callback onto the
GPU. Add a kernel only when the per-element operation, inputs, output and
resource lifetime are explicit enough to test on both targets.
