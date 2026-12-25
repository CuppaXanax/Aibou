# R12: Dense dynamic-lighting sequence evidence

`PrismDynamicCertificationTests` exercises the existing CPU R5
`DynamicLightingRenderer` and R4 `PathTracer` APIs on one shared, scene-linear
`PathScene`. The synthetic 48x36 room contains 24 separately identified box
instances, a sliding door, a planar glossy panel, an overhead area light and
an off-camera area emitter reflected by the panel. No rendering or public API
was added.

The test renders five uninterrupted frames of the initial static scene,
measures planar/traced/screen reflection hits and probe indirect luminance,
and checks relative RGB RMS between settled frames. It then moves and
intensifies the emitters, slides the door open, switches both emitters off,
and restores the lit scene. It records image response and indirect-light
response, rejects leaked indirect energy in the dark revision, and verifies
that indirect light recovers. Calls do not force camera cuts; scene revisions
are published through `SetScene`.

One 64-spp, four-bounce CPU `PathTracer` render records scene-linear mean-Y
error and relative RGB RMS against the dynamic image. These are reported,
not used as pass thresholds: this small stochastic film has different
subpixel coverage, while the gate focuses on measurable reflection coverage,
edit response, dark-scene rejection, and temporal stability. Results should
not be read as a frame-time claim or full R4 parity.

## Run and capture

From the repository root in PowerShell:

```powershell
dotnet test .\tests\Aibou.IntegrationTests\Aibou.IntegrationTests.csproj -c Release --filter "FullyQualifiedName~PrismDynamicCertificationTests" --logger "console;verbosity=detailed"
```

## Windows CPU measurements

[R12 build](r12.md), no graphics device. On 256 triangles, the last two
static changes were 1.82% and 2.57% RMS; the stable frame reused 1,728/1,728
history samples, with 89 planar geometry hits and no screen or non-planar
hits. Mean indirect Y was 1.484645. The emitter edit changed both image and
bounce on the first frame; after four frames RGB changed 82.16% and indirect
Y rose 91.53%. Opening the door changed RGB by 1.91%, smaller than some
static changes. To distinguish motion from noise the test also projects
the observed change onto the matched Reference change (`dot(actual, ref) /
dot(ref, ref)`): 87.09%. Lights off rejected all history on the first frame,
with zero indirect Y; restoring lights recovered to 2.905206.

The 64-spp film measured mean Y 32.91165 dynamic vs 31.75430 Reference
(3.64% error), but **69.83% relative RGB RMS**. Repeating with identical
center rays, 192 samples per ray and four bounces isolates the discrepancy:

| State | Energy error | RGB RMS | Non-panel RMS | Panel share of squared error | Bright overlap / Reference | Non-panel indirect Y dynamic / Reference |
|---|---:|---:|---:|---:|---:|---:|
| Rest | 3.66% | 67.59% | 15.61% | 99.93% | 69 / 114 | 1.9318 / 2.8788 |
| Relit | 2.33% | 67.41% | 13.60% | 99.91% | 48 / 107 | 3.7001 / 5.4475 |
| Open | 2.28% | 67.37% | 14.13% | 99.90% | 48 / 107 | 3.8873 / 5.7120 |

Bright means linear red above 100 on the 400 visible panel pixels. Every
bright dynamic pixel overlapped a bright Reference pixel, but many Reference
pixels were missed. The planar strategy traces a single specular direction,
not the rough lobe of the 0.14-roughness metal. Non-panel Reference bounce
is the difference between four and one bounce. The comparison catches
missing highlights and weak bounce even when whole-frame energy looks close.

## Scope and gaps

This is a CPU transport sequence on hand-authored ray geometry. It does not
exercise `RenderScene` extraction, an animated raster door, standard-renderer
integration, the GPU dynamic-lighting composite, D3D12/Vulkan parity,
production resolution, latency budgets, many-light scaling, screen-space
reflection stability in the raster graph, or shadow-leak analysis. The dark
scene check proves that stale dynamic probe contribution is rejected after a
scene revision; it does not establish general indirect-light energy
conservation. These are small deterministic probes, not a production
quality budget. This is a
bounded R12 evidence slice, not completion of the ADR-0036 Dynamic Lighting
commitment.
