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

## Native GPU follow-up

The companion `DynamicLightingGpuTests.NativeDynamicTransportMatchesGpuReferenceOnDenseRoomGlossyPanel`
compares the same extracted dense room against the GPU `PathTracer` Reference
on D3D12 and Vulkan. The corrected-camera run reported at snapshot
`a05388fd` produced identical backend results: glossy-panel RGB RMS 18.97%,
panel energy error 2.4%, 106/117 overlapping Reference highlights (90.60%),
and whole-room RGB RMS 19.05%. The maintained test gates these at <25% panel
and whole-room RMS, <10% panel energy error, and >75% highlight overlap.

`DynamicLightingGpuTests.NativeDynamicTransportRunsAt1080pWithoutCpuHistoryBuffers`
now sweeps the extracted dense room at 1920×1080, verifies a nonempty lit HDR
capture, and reports CPU and GPU frame p50/p95/p99, dynamic-pass timestamp
diagnostics, per-frame upload and managed-allocation percentiles, and explicit
GPU buffer/texture bytes. Stable frames rotate through one quarter of the
8×8-tile groups per frame until
each pixel has 32 actual samples, then continue sampling with a 32-sample
capped running average; one initial full-resolution frame plus 124 rotating
tile phases gives 125 convergence frames for the 32-spp comparison.
The 1080p sweep warms for 128 frames to reach that target before its unchanged
120-frame timed window. It asserts zero managed allocations per steady frame.
The 60-fps acceptance gate uses full GPU-frame p95;
the Vulkan pass timestamp alone was reported as an implausible 0.01 ms and is
not used as the sole performance gate.

Windows ARM64, native GPU run after commit `54a561fa`: the 48×36
comparison passed on both backends after 125 convergence frames. Panel RGB
RMS was 17.57%, whole-room RMS 17.70%, panel energy error 1.41%, and 111/117
Reference highlights overlapped, against the unchanged 64-spp GPU Reference.
The stable 1920×1080 sweep used 128 warm-up frames, one capture, and 120 timed
frames while continuing one-quarter-tile sampling. Full GPU-frame p50/p95/p99
was 7.78/8.30/8.80 ms on D3D12 and 6.98/7.68/9.27 ms on Vulkan; measured
thread allocations were zero and uploads were 6,928 bytes/frame. These
stationary-view measurements do not establish moving-camera performance.

## Non-ray-query HLSL fallback

Bindless Shader Model 6.6 HLSL tiers now use a distinct GPU compute-traversal
permutation when hardware ray queries are unavailable. Geometry revisions
build a median-split, threaded BVH for stackless GPU traversal; the same
transport shader handles diffuse/glossy paths, lights, emitters, and temporal
history. `SetScene` and bound-scene refresh continue to publish normal scene
and emissive edits. This path does not construct TLAS/BLAS resources, trace
pixels on the CPU, or read back an image for runtime transport.
Primitive and escape indices are stored as bit-cast 32-bit metadata, and
invalid escape links fall through to the next node to guarantee progress.

Both DXC permutations (hardware ray query and compute BVH) compile offline.
A forced software-D3D12 emissive-edit integration regression is included,
but was not run under the current CPU-only validation restriction; native
verification is also paused because the packaged M3Stock readback currently
hits a Vulkan watchdog before reaching the dynamic probe. The fallback has no
measured image-quality or frame-time results yet, and its BVH build/traversal
cost has not been benchmarked.
