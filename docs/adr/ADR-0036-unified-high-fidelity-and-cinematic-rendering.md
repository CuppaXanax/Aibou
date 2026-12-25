# ADR-0036: Unified high-fidelity and cinematic rendering

## Status

Accepted direction, 2026-12-24. **Project Prism** is the working name.
R0 is the contract and baseline gate for the [R1 dispatch](../rendering/r1.md).
No new rendering capability is certified by this decision.

## Context

A game and a vertically framed animated short should be able to use the
same scene. An animator should be able to pose a character interactively,
light a shot, then render it at higher quality without exporting to another
application or rebuilding its materials. A renderer engineer should be able
to measure a real-time approximation against the same shot under a more
accurate light transport model.

Build on the [render graph](ADR-0003-render-graph-and-scalability.md),
[virtual geometry](ADR-0010-virtualized-geometry.md),
[virtual production](ADR-0018-virtual-production.md) and
[programmable materials](ADR-0035-programmable-material-surfaces.md).
The [engine capability matrix](../capability-matrix.md) describes existing
work; the checklist below describes the intended destination.

## Decision

**One scene, one material system, one lighting vocabulary, multiple ways
to compute an image.** The five pillars are promises to users, not five
renderers, asset formats, or mutually exclusive project settings.

### R12 product commitments

| Pillar | Inspiration | What Aibou promises | Required demonstration |
|---|---|---|---|
| Aibou Standard | Unity URP | Scalable, portable, practical real-time rendering | Run one packaged scene across the supported desktop and browser tiers, including a non-RT configuration. Show the selected features, visual differences and frame costs. |
| Aibou High Fidelity | Unity HDRP | Physically based, cinematic, modern desktop rendering | Relight an animated portrait and an indoor/outdoor shot with physical lights, HDR environments, calibrated cameras, shadows, atmosphere and temporal reconstruction. |
| Aibou Dynamic Lighting | Unreal Lumen | Dynamic indirect light, reflections and many-light rendering | Move lights, open a door and change emissive surfaces in a dense scene without rebaking. Compare bounce, reflection coverage, latency, leaks and stability to Reference. |
| Aibou Virtual Geometry | Unreal Nanite | Extremely detailed scenes with minimal manual LOD authoring | Cook source meshes without hand-built LOD chains. Traverse a large scene under a fixed residency budget and measure detail, popping, misses and recovery under pressure. |
| Aibou Reference | Blender Cycles | Progressive, physically motivated path-traced rendering | Demonstrate CPU/GPU convergence on calibrated scenes and render a resumable animated shot with sampled lens, shutter, indirect light and linear EXR output. |

These are capability targets, not claims of algorithmic or product parity.
R12 cannot close by demonstrating just one spectacular still or by adding
five preset names.

### Shared boundaries

1. **Scene and time.** Extract a versioned render view of geometry, pose,
   morphs, materials, textures, lights, environment, camera and time. Specify
   resource ownership and lifetime. A snapshot need not copy the world per
   frame. Evaluate a subframe without advancing gameplay or replaying events.
   Changes, cuts and discontinuities invalidate affected histories and samples.
2. **Transport.** Raster, hybrid and progressive paths consume that view.
   Keep the graph optional and preserve `AddStandard3DRenderer()` defaults.
   Dynamic lighting and virtual geometry are capabilities used by compatible
   paths. A CPU reference must work without a hardware RT device.
3. **Materials.** Reuse stable identities, typed parameters, overrides and
   renderer-owned resources. A surface evaluator describes properties; a
   custom direct-light response is **not** automatically a sampleable BSDF.
   Physical lobes must agree on evaluation, sampling, probability density,
   emission and boundary semantics. Specify ray-hit attributes, texture
   footprints, alpha and displaced geometry. Reject unsupported combinations
   explicitly; never substitute stock PBR for a stylized material silently.
4. **Images.** Produce scene-linear HDR before display transforms. Carry
   primaries, units, alpha convention and exposure state explicitly. Accumulate
   and filter in linear light. Apply the selected display transform once;
   preserve untonemapped output for comparison and compositing. Separate
   radiometric validation from artistic grading and deliberate NPR choices.
5. **Delivery.** Author shaders in C# with `[AibouShader]` and `[ShaderModule]`.
   Keep portable math CPU-callable; isolate stage-specific operations.
   Follow [ADR-0034](ADR-0034-shader-contracts-and-packaged-execution.md)
   for cooking and compiler-free playback. Report requested versus selected
   features, unsupported reasons and explicit fallback policy before rendering.
   A missing required capability or archived variant is an error.

Interactive, cinematic preview, cinematic final and reference are quality
policies, not separate scene types. Target 8-33 ms, 100-1,000 ms and 1-30 s
per frame respectively for the first three as **planning ranges**, not
approved budgets. Reference targets convergence, not a wall-clock limit.
Specify hardware, resolution, sampling, denoising and scene before comparing.

## Delivery and dependencies

R1-R12 are the twelve workstreams and their acceptance milestones. They
replace the preliminary eight-batch numbering. Numbers do not impose twelve
serial barriers. Start independent work once its input contract is accepted;
close each row only with linked evidence. R12 measurement starts at R0.

| Gate | Scope and exit evidence | Depends on |
|---|---|---|
| R0 | Lock conventions, ownership, capability policy and baseline scenes. Prove a shared camera/material/light sample through two consumers. | [R1 entry gate](../rendering/r1.md#r0-entry-gate) |
| R1 | Physical units, HDRI/IBL, projections, exposure, color and linear output. Pass the [calibration suite](../rendering/r1.md#acceptance). | R0 |
| R2 | Area lights, point shadows, soft/contact shadows, caching, cookies, IES and linking. Validate a [studio rig and moving occluders](../rendering/r2.md#acceptance). | R1 units and light contracts |
| R3 | CPU BVH, DXR and Vulkan queries, animated refits, hit attributes, texture LOD and alpha. Compare [hit identity, distance and coverage on a moving mesh](../rendering/r3.md#acceptance). | R0 geometry and material view |
| R4 | Progressive CPU/GPU path tracing, deterministic sampling, next-event estimation, MIS, emissive meshes, multiple bounces, lens, shutter, adaptive sampling and checkpoints. Verify [energy and convergence](../rendering/r4.md#acceptance) against independent references. | R1, R3, one R2 area light and R8 core lobes |
| R5 | Dynamic GI, radiance caching, many-light sampling, probes, planar/screen/traced reflections, refraction and transparency. Measure [motion and lighting changes against R4](../rendering/r5.md#acceptance). | R2, R3, R7 history; R4 for comparison |
| R6 | Physical sky, time of day, local and heterogeneous volumes, fog, shafts and clouds. Validate [extinction, scattering and temporal stability](../rendering/r6.md#acceptance) through a day/night transition. | R1, R2; atmosphere-specific resolve ahead of R7 |
| R7 | Temporal reconstruction, reactive masks, disocclusion, dynamic resolution, denoising and optional vendor adapters. Test [animated edges, particles, reflections and camera cuts](../rendering/r7.md#acceptance). | R0 view history; R4 noisy inputs for denoising |
| R8 | Principled and character materials: diffuse/GGX first, then coat, fabric, anisotropy, transmission, absorption, iridescence, skin, eyes, hair, ramps and outlines. Verify [physical lobes numerically and stylized intent visually](../rendering/r8.md#acceptance). | R0 material semantics; R1 calibration; R4 for final parity |
| R9 | Terrain, foliage, water, underwater views, decals, particles and large-world streaming. [Traverse a populated outdoor scene through origin shifts](../rendering/r9.md#acceptance). | R0 scene; integrate R5, R6 and R10 |
| R10 | Harden cluster cooking, culling, visibility resolve, geometry and texture residency, virtual shadows and animated-content policy. [Stress cold and constrained caches](../rendering/r10.md#acceptance). | R0 geometry and budgets |
| R11 | Production shots, preview, render queue, AOVs, masks, light groups, compositing, tiling, resume, audio, encoding, CLI and distributed jobs. [Reproduce and resume a final short](../rendering/r11.md#acceptance). | R0 time/output; R1 readback; R4 and R8 for final |
| R12 | Certify the five demonstrations above, compatibility, scalability, performance, tools and support matrix. Name sustain owners and publish limitations. | R1-R11 evidence |

### Parallel delivery

Use bounded GPT-6-or-later Luna assignments with disjoint file ownership.
One integrator owns shared contracts, public API baselines, renderer options,
scene, graph wiring, shader bindings and SDK changes. Agree fixtures and
interfaces before splitting producers from consumers. Prefer 6-12 independent
lanes when resources permit; serialize shared-output builds, GPU measurements
and golden review. Land verified slices, not a single end-of-project merge.

- **Start:** R1 calibration alongside R3 CPU traversal, R7 history tests,
  R8 diffuse/GGX math, R10 residency stress and R11 shot fixtures once their
  R0 contracts exist. No speculative backend ports on the critical path.
- **First cinematic milestone:** join R1 + one R2 softbox + R3 + R8 core
  into R4. Connect R11 early. Preview and render the same original character
  shot at 1080x1920, 24 fps, with pose, morphs, dialogue, a cut and a moving
  light. Scale to a 30-second, 720-frame sequence with interruption/resume.
  Do not wait for terrain, oceans or a complete real-time GI system.
- **Real-time milestone:** combine R2/R3/R5/R7 in the light-change scene.
  Integrate R6/R9/R10 in the exterior traversal. Compare both with the
  reference where supported, including sequences rather than stills alone.

## Certification and consequences

For every feature record its workstream, owner, supported strategies and
backends, limitations, named scene, tests, build identity, measurements and
documentation. Distinguish prototype, integrated, validated, production
and sustain. An enum, sample-only workaround or fallback is not a green
check. Track deliberate alternatives and out-of-scope platform integrations
explicitly rather than counting them as shipped.

Use [ADR-0033](ADR-0033-golden-image-tests.md) for reviewed, redistributable
engine comparisons. Keep demo smoke captures separate. Compare linear error,
convergence and temporal behavior as well as display images. Record CPU/GPU
time, memory, uploads, steady-state managed allocation deltas, cook time,
archive bytes, variants and pipelines. Require no new hot-path allocations,
no variant growth for ordinary value edits and reviewed per-tier budgets.
Verify compiler-free packages, trimming and NativeAOT where supported.

Missing Windows D3D12/Vulkan, native Linux Vulkan or browser WebGPU evidence
keeps the relevant certification open, **not unrelated development**. Do not
require every strategy on every device. Publish a supported combination or
an explicit rejection. Carry forward the [release backlog](../../TODO.md#shader-sdk-release-evidence).

This costs more than independent demos: shared contracts must survive
animated data, temporal history and offline sampling. In return, an artist
can change transport without reauthoring a shot, and the team can test
approximations against a reproducible reference. Do not fork the scene,
replace working exporters or require hardware RT for Standard.
