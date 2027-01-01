# ADR-0035: Programmable material surfaces and renderer integration

## Status

Accepted direction. M1 through M4 and the M5 production exercise are
implemented. Full-matrix sustain remains open. Windows D3D12/Vulkan
installed-SDK and live WARP acceptance are recorded below. Live
RSM/outline captures and Linux/browser runtime replay remain unverified; this
is not a release hold. The decision extends
[ADR-0034](ADR-0034-shader-contracts-and-packaged-execution.md); the
[S6 release backlog](../../TODO.md#shader-sdk-release-evidence) does not block
this implementation.

## Decision

**A material author writes C# functions describing geometry, surface properties
and light response. Aibou supplies the render passes and ships the result.**
An ordinary game should be able to reference a material library, instantiate
and vary its materials, assign them to meshes and publish. It should not need
shader paths, backend switches, physical bindings, pass registration or a
runtime compiler.

Use the existing shader generator, material registry, pass families and
packaged variant planner. Give handwritten C# and bounded shader graphs the
same semantic contract, defaults and validation. They need not share a syntax
or intermediate representation. Do not require authors to reimplement a
`[ShaderModule]` as graph nodes. Keep supported math CPU-callable; GPU-only
operations such as screen derivatives must have explicit stage constraints.
Backend source is generated, never a second hand-authored implementation.

### Why this needs a decision

HeadLab's original comparison tool uses a custom mesh pass. Its clay shader also
owns lights, shadows approximated by contact terms, and a separate antialiasing
resolve. Those are not reasonable requirements for adding fingerprints to a
mesh. Sprout is different: it raymarches its own geometry. It should share
clay math without having to pretend the head is a rasterized mesh.

There are already two useful extension points:

- [SurfaceModule](../../src/graphics/Aibou.Rendering/Shaders/Modules/SurfaceModule.cs)
  calls `EvaluateSurface` and `EvaluateCustomLighting` through `ShaderExtern`.
  Graphs supply these functions today. The internal structs include renderer
  data; making those structs public verbatim would freeze the renderer layout.
- [ShaderSurfaceComposition](../../src/graphics/Aibou.Rendering/Shaders/ShaderSurfaceComposition.cs)
  inherits a family and replaces selected **programs**. Replacing a forward
  program is not the same as supplying a surface function to that program.

Add the missing function-level extension, not a third material system.
Explicit whole-pass overrides remain available for unusual programs. Use a
renderer feature for additional scene work and a bare graph for a genuinely
different renderer. Neither is the default way to author a material.

### Contract and ownership

| Author supplies | Engine guarantees |
|---|---|
| Family, typed inputs, outputs and reusable functions | Stable generated references, documented units, coordinate spaces, defaults and stage legality |
| Parameters, textures, samplers and per-instance values | Packing, lifetime, bindings, dependency tracking and compatible batching |
| Coverage and deformation, including conservative displacement limits | Consistent silhouettes, culling, depth, shadows and motion history on supported paths |
| Surface properties and optional light response | Light selection, visibility, indirect inputs, HDR composition, fog, exposure, AA and presentation |
| Bounded feature choices | Identical runtime and cook selection, deduplication, actionable errors for unsupported combinations |

Keep material data independent of render targets and light-list layouts.
Define linear color, world-space unit shading normals and perceptual roughness
at the boundary. Separate reusable surface data from view-dependent raster
operations. A future path tracer might consume the former; screen derivatives
and arbitrary stylized light responses are **not** automatically portable
scattering functions. No path tracer, GI rewrite or renderer selection is
part of this decision.

## Delivery plan

Each wave extends the same installed-SDK fixture and records its evidence
here. Each depends on the previous wave's exit. A sample screenshot alone
does not close a wave.

### M1. Evaluate a C# surface inside the standard renderer

**First dispatch:** prove a library-defined evaluator can change standard
surface values on an ordinary opaque mesh using the stock forward program.
The [M1 contract and acceptance record](#m1-contract-and-acceptance-record)
defines the slice.

- [x] **M1.1 Contract.** Add `[SurfaceEvaluator]` with the exact static
  `SurfaceValues Evaluate(SurfaceValues input)` signature and a generated
  `HasEvaluator` surface-contract flag. The semantic values are UV,
  linear base color, world-space normal and roughness; coverage remains
  renderer-owned. A missing evaluator retains the existing surface path.
  Generated shader and surface identities remain the registration authority.
- [x] **M1.2 Composition.** Translate the evaluator and supported reachable
  helpers to HLSL and WGSL. Helper-body edits invalidate generated artifacts.
  The generated module/surface reference is used for surface registration;
  the contract does not add entries or a GPU program.
- [x] **M1.3 Windows acceptance.** A fresh installed `win-arm64` SDK package
  passed `-SurfaceReplay` without a compiler on Direct3D 12 and Vulkan, with
  distinct standard/evaluator pixels and the expected pipeline set. Naga,
  live WARP comparison, relighting and occluder evidence are recorded below.
  Browser/Linux runtime replay remains unverified.

#### M1 contract and acceptance record

Recorded 2026-12-24.

The author-facing declaration is a single standard-family surface and one
provider:

```csharp
using Aibou.Shaders;

[AibouShader("Game/Glaze")]
[ShaderSurface("Standard", ShaderSurfaceFamily.Standard)]
internal static partial class GlazeShader
{
    [SurfaceEvaluator]
    internal static SurfaceValues Evaluate(SurfaceValues input)
    {
        SurfaceValues output = input;
        output.Roughness = Brush.Grain(input.TexCoord);
        return output;
    }
}

[ShaderModule]
internal static class Brush
{
    internal static float Grain(Float2 uv) => uv.x * 0.35f;
}
```

`Evaluate` must be static, non-generic, named exactly `Evaluate`, take one
`SurfaceValues` value and return `SurfaceValues`. Copy the input to retain
unchanged values. The evaluator can adjust base color, normal and roughness;
UV is input-only, and coverage is not part of this contract. Its scope is the
standard material surface evaluation before lighting, not shader stages,
texture sampling, geometry, coverage, lighting ownership or pass composition.

The translator lowers supported C# in the evaluator and reachable static
helpers on the shader class or in `[ShaderModule]` types. The focused generator
test changes `Brush.Grain`'s constant and verifies that both generated HLSL
and WGSL text change. Naga validated the actual generated `GlazeShader` WGSL
linked with stock `ForwardMain` WGSL, both through a direct CLI run and a
permanent regression test. Arbitrary .NET execution and hand-authored
HLSL/WGSL are outside the boundary.

An evaluator requires exactly one Standard surface. It cannot be combined
with shader entries, programs, templates, pass overrides, declared or used
resource bindings, advanced feature requirements, or stage-only inputs.
Focused negative cases report `AIBOU092` for a wrong result type, a non-Standard
family, a coexisting shader entry, bindings, or a stage-only declaration such
as `[NumThreads]`. More than one `[SurfaceEvaluator]` is ambiguous and reports
`AIBOU093`. There is no evaluator entry or program to select.

Register the generated reference before resolving materials:
`materials.RegisterSurface(GlazeShader.Surface, GlazeShader.Module)`. For a
`.aiboumat`, use its `surface` identity; obtain `contractId` and `surfaceId`
from `GlazeShader.Surface.ContractAssetId` and `.SurfaceId`. These identities
default to the declared shader and surface names, not the C# type name;
explicit stable-ID attributes can override them.

The Windows replay used a freshly installed `win-arm64` SDK and
`-SurfaceReplay`, with no source compiler available at runtime, comparing stock
Standard against `GlazeShader`. D3D12 and Vulkan each reported four pipelines.
The red and blue RGBA samples were `4C0202FF` and `02024CFF`; the tilted-red
probe's red-channel byte was `20`. For the polished 5×5 luma probe, D3D12
changed from `166.937` to `227.097`, and Vulkan from `166.92` to `227.08`.
Both increases are about `60.16`, exceeding the threshold of `20`.

On live WARP, CPU-authored Standard and the GPU evaluator matched RGB exactly
at `(44,44)`—`(196,22,26)`—and `(84,44)`—`(21,22,208)`—within the declared
±3 tolerance. This records those probes, not a general CPU/GPU parity claim.
The live polished patch matched the D3D12 package result; relighting and
occluder assertions passed.

M1 is accepted for the tested Windows paths without an authored pass or custom
source provider. Browser/Linux runtime replay remains unverified. This does
not close M2's deformation and coverage consistency work or claim broader
cross-pass parity; it creates no release hold.

### M2. Keep deformation and coverage consistent across passes

- [x] Add a vertex modifier at a specified point relative to morphs, skinning
  and world transforms. Make rest coordinates, current and previous inputs
  explicit. Define first frame, teleport and missing-history behavior.
- [x] Use the shared vertex factory where available. Audit outline, meshlet,
  skin-cache and other bypass paths separately. Expand bounds conservatively;
  reject unsupported combinations before publish.
- [x] Share cutout evaluation between color, depth, shadow, reflective shadow
  map and applicable outline paths. Restrict coverage to inputs available in
  those passes. Do not run the full lighting function for a shadow fragment.

#### M2 API and implementation notes

The author-facing signatures and a working combined example are documented
under [Standard vertex and coverage hooks](../jam.md#standard-vertex-and-coverage-hooks).
A standard surface may combine any subset of the existing
`[SurfaceEvaluator]` with `[VertexModifier(maxDisplacement)]` and
`[CoverageEvaluator]`. Each present provider is static, non-generic, and has
its exact contract name and signature: `SurfaceValues Evaluate(SurfaceValues
input)`, `Float3 Displace(Float3 restPosition, Float3 position, Float3 normal,
Float2 texCoord, float time)`, and `float Coverage(Float2 texCoord, float
alpha)`. There is one Standard surface, no shader entries/programs, templates,
pass overrides, bindings, advanced feature requirements, or stage-only
inputs. Supported reachable C# helpers are translated; raw shader source is
not an authoring path.

`Displace` receives the original object-space position, the current morphed
object-space position and normalized morphed normal, and primary UV. Its
`time` is total elapsed seconds (not a frame delta). Its return value is an
object-space offset added after morphing and before skinning/world transforms;
the same function is evaluated for the previous morphed position and previous
rendered time when history exists. With no history, the current modified
position is reused for the previous vertex. The finite positive
`maxDisplacement` is a conservative upper bound on returned offset magnitude
used to expand culling bounds.

M5 adds a second accepted `Displace` signature with four trailing `Float4`
arguments (`custom0` through `custom3`). They carry the resolved material
rows, including instance overrides, without adding a shader variant per
value. Current and previous evaluations use the same current rows; motion
history covers time and morph changes, not edits of the rows themselves.

`Coverage` returns updated alpha. The renderer applies the material alpha
cutoff to that value on supported color, depth, shadow, reflective-shadow-map,
and applicable outline passes; it does not run full lighting for shadow
coverage. `MeshletForward` does not support displacement or coverage, and
those combinations are rejected during planning/cooking rather than silently
falling back. Desktop capability tiers omit unsupported meshlet variants;
an explicit request for a meshlet pass with these hooks is rejected. In
contract metadata, `HasEvaluator` retains its M1 meaning,
`MaxDisplacement` is zero when no modifier is present, and `HasCoverage`
indicates a coverage provider. Hooks are flattened into the generated module
artifact without GPU entries.

#### M2 implementation and Release WARP evidence

Recorded 2026-12-24. Release WARP WaveCutout verification passed 3/3 runs.
Coverage includes static, skinned, morphed, and combined geometry; a displaced
vertex outside the original bounds; shadow silhouettes; time-driven
deformation; motion vectors compared with independently projected previous
positions; and TAA history reset. DXC and Naga validated the combined Standard
forward hooks. Pass archive replay was verified. This is not a live RSM or
outline capture claim: those captures remain unverified.

A fresh compiler-free `win-arm64` installed SDK package passed on both D3D12
and Vulkan, each with six pipelines. Both backends produced the same RGBA8
probes: pigment `C5110CFF`, cutout `7AA5CCFF`, and displaced `C1100BFF`
against stock `77A2C8FF`. In selected Release runs, 202 unit tests and 115
integration tests passed. These package and pass-archive results do not replace
live RSM/outline captures or establish Linux/browser runtime behavior.

**Exit:** An animated, cutout fixture on static, skinned, morphed and combined
meshes matches expected silhouettes in color, depth and shadows. Compare
motion vectors to independently projected prior positions and inspect TAA
under motion and history reset. Test a displaced vertex outside original bounds.

### M3. Author light response and bind material resources

- [x] Provide typed material parameters, texture and sampler access, instance
  overrides and object/rest-space data for triplanar detail. Exercise two
  instances sharing a template without leaking values or duplicating programs.
- [x] Compose C# light response alongside graph lighting. Specify per-light
  versus once-per-surface execution, radiance, attenuation, visibility and
  indirect terms. Apply shadows, ambient, emissive and fog exactly once.
- [x] Prove directional and local light response, occlusion and indirect-only
  scenes. Keep existing PBR, MToon and Unlit behavior when hooks are absent.

**Exit:** Clay and a second, independently authored stylized material react
to moving scene lights and shadow casters without game-owned light loops.
No clay-specific symbols in the engine. Document the supported family,
pass, resource and backend combinations, including explicit exclusions.

#### M3 contract and acceptance record

`Evaluate` runs once per shaded surface fragment. It can read rest position
and normal, pre-skin object position, four custom vector rows with scalar
or vector instance overrides, and the material's `custom0` texture through
the renderer's linear-wrap sampler. These limits describe the inline M3 ABI.
[Typed materials](../rendering/typed-materials.md) add independent parameter
blocks and derived texture sets without changing that ABI. `EvaluateLight` replaces only the
Standard direct response per directional or selected local light, including
the cosine term. The renderer applies radiance, attenuation and visibility;
indirect light, emissive and fog remain outside the light loop. See the
[authoring guide](../jam.md) for the exact signatures and restrictions.

Recorded 2026-12-24. Release WARP readbacks exercised the sample-only
triplanar Clay and cel Enamel materials with moving directional and point
lights, occluders and sky irradiance with no direct contribution. Clay
also demonstrated texture sampling, independent overrides and clearing on
two instances without new pipeline misses. DXC and Naga validated linked
forward and transparent shaders. Selected Release tests passed: 247 unit,
121 integration.

Fresh compiler-free installed Windows ARM64 D3D12 and Vulkan replays each
created seven pipelines. Both produced identical RGBA8 instance probes
`E32F31FF` and `1B1CD4FF`, neutral `DFE0E2FF` vs stock `CED0D5FF`, and
smooth/rough luminance 227.93/207.86. This is not browser runtime evidence.

### M4. Finish the author-to-player workflow

- [x] From a referenced library, discover a material without running game
  code. Generate typed instance accessors and preserve serialized identities,
  defaults and overrides across reload, cook and publish. Version incompatible
  layouts and give an actionable migration or recook diagnostic.
- [x] Extend ADR-0034's installed consumer, not a parallel publisher. Cover
  normal and no-build publish, trimming, NativeAOT where supported, profile
  switches and missing variants. Reject invalid signatures, resource layouts
  and unsupported stages at the authoring site where possible.
- [x] Exercise dependency edits, successful hot reload, rejected incompatible
  edits and cleanup. Preserve the last good pipeline. Expose the selected
  family, providers, bindings and variant reason in developer diagnostics.

**Exit:** A project outside the checkout uses only the packaged SDK, a
material library and content. A clean publish and an incremental edit both
produce the intended pixels without manual manifests or runtime compilation.
Document one end-to-end tutorial and a migration path from a custom pass.

#### M4 authoring and acceptance record

The [material library tutorial](../jam.md#discover-edit-and-migrate-a-material-library)
covers generated setters, serialized layout versions, frame-boundary reload
and migration from a custom pass. [Material diagnostics](../diagnostics.md#material-surface-diagnostics)
explain the registered surface, bindings and cached variants on demand.

Recorded 2026-12-24. The installed `-SurfaceReplay` consumer outside the
checkout passed on Windows ARM64 D3D12 and Vulkan without runtime compilation.
Normal, no-build, trimmed and NativeAOT publishes all returned `DFE0E2FF`
for the authored default. A normal republish after NativeAOT retained that
pixel. Editing only the referenced pigment helper and repeating the same
publish changed it to `E4E5E7FF` on both backends (one asset cooked, eight
reused). Switching the live source to PBR changed `E1E2E4FF` to `D3D5DAFF`;
selecting the custom surface and clearing the override both restored the
source pixel. Each run rejected a deliberately missing variant.

WARP verified live replacement of a generated evaluator, instance override
retention, clearing and unchanged pixels after layout and artifact rejection.
A separate forced compiler failure verified rollback, retry and pipeline
retirement. The frame-boundary sink was exercised with a synthetic code
change, not a live IDE session. Selected Release tests passed: 330 unit and
131 integration. This does not certify the M5 release matrix.

### M5. Prove production use and decide sustain status

- [x] Move HeadLab's normal mesh presentation to the standard renderer.
  Keep reconstruction, comparison views and error visualization separate.
  Keep `samples/Materials/Clay` reusable by the raster material and Sprout's
  raymarcher. Do not require the external model in CI; use a redistributable
  fixture for engine regressions.
- [x] Capture matched framing, resolution and poses before migration. Review
  silhouette, arm-edge AA, fingerprints, highlights and cast shadows against
  the baseline. Retain the supersampled reference until standard presentation
  passes review. Record intentional lighting changes, not just new goldens.
- [x] Exercise existing graph consumers, animated MToon, a moving cutout
  and Sprout. Use [ADR-0033](ADR-0033-golden-image-tests.md) for engine
  comparisons and separate demo smoke captures. Record per-backend tolerances,
  hardware, build identity and failures.

**Exit:** Run the ADR-0034 release matrix on Windows D3D12 and Vulkan, native
Linux Vulkan and browser WebGPU. Compare against reviewed budgets for cook
time, archive size, variants, pipelines and frame cost. Require zero added
steady-state managed allocations and no new variants from changing ordinary
parameter values. Missing runners, unexplained visual regressions or silent
fallbacks keep the corresponding gate open.

#### M5 production exercise

HeadLab now registers a Standard surface and indexed meshes, not a render
pass, for ordinary viewing. Run `dotnet run -c Release --project
demos\Aibou.HeadLab -- "<local-model.glb>"` with the original study asset.
`--compare` opts into the original three panels, 2x supersampled resolve and
`H` error visualization. `--measure` remains geometry-only. `--capture
--layers` writes the matched views, individual layer controls and (on the
standard path) a shadow-off control to the temporary directory. Add
`--vulkan` for the other backend. No external asset or demo golden is needed
for engine CI.

The [material](../../demos/Aibou.HeadLab/ClayMaterial.cs) shares displacement,
fingerprint decoding, normal reconstruction and pigment with the raymarcher.
Its `custom0` **texture** holds prints; the independent custom **rows** hold
part kind, layer mask and object-space facing. The turntable moves the camera
and studio rig around an identity-world mesh. It uses a long lens rather than
requiring an orthographic renderer. The standard path uses a shadowed key,
three local lights, PBR roughness and ACES instead of display-space lighting
and painted contact shadows. Wax is a warm tint, not subsurface transport.
The standard material does not consume vertex colour; a small palette stores
the mean linear colour of each triangle crossing atlas islands.

On Windows ARM64 (.NET SDK 11.0.101,
base `7d5ce2c4eb8f` plus working changes), the WARP typed-edit fixture
changed tint and moved a quad, verified green beyond its original edge,
and measured **0 B** on the calling
thread across 30 edit-and-render frames after warmup. Cached variants,
compilations, pipeline creations and misses did not grow. This is not a
process-wide allocation measurement.

HeadLab Release `25A1682DF99F` (DLL SHA-256 prefix): all nine `--compare`
images were pixel-identical to their own pre-migration backend, including
error visualization. Compared the right-hand 480x480 panel to standard
front, quarter, side, back, head, paw, feet and tail at the same focus and
scale. Foreground mask intersection/union was 98.64–99.69% (any channel
more than 12 away from the slate background). TAA over a full 16-frame
jitter cycle smoothed the visible steps left by FXAA on the paw/arm.
Highlights are tighter and glossier, fingerprints more subdued and the
cast shadows under the arms and across the feet more distinct. All eight
layer controls changed pixels on both backends. Disabling ridges changed
479/476 head pixels and disabling shadows changed 13,112/13,110 quarter-view
pixels by more than three levels (D3D12/Vulkan). Cross-backend RGB RMSE
was 0.055–0.222, with a worst single-channel difference of 50. These are
demo observations, not new engine goldens or approved thresholds.

The first cut exposed white seam triangles and an exhausted Vulkan upload
ring. The indexed mesh and seam palette fixed the former. For upload bursts
larger than 16 MiB, Vulkan now tracks copy sources separately and retires
temporary pages with the frame fence instead of increasing the standing
allocation. The cutout fixture also exposed clears before binding depth
attachments on Vulkan; the depth prepass now binds before clearing.

Existing graph consumers and ADR-0033 WARP comparisons ran without updating
goldens. The Vulkan semantic checks use a redistributable animated MToon
fixture (pose restoration RMSE ≤ 0.25, SSIM ≥ 0.999) and require a moving
cutout edge to shift by at least two pixels both with and without depth
prepass. They are not Vulkan golden certification. Integrated DXC initially
rejected the five-argument adapter because its extra arguments lacked
types. Both target emitters now type the unused rows explicitly. The final
Release selection passed 93 unit and 21 integration tests, including the
legacy cutout, large Vulkan upload and typed-edit allocation regressions.

Sprout smoke captures (Release DLL SHA-256 prefix `1C177FE1A7A4`) were
repeatable on each backend. Across D3D12/Vulkan rest, pins, clay, jelly and
the two dedicated clay views, worst RMSE was 0.118 and minimum SSIM 0.999990.
One pinned pixel differed by 144; this is not byte parity. The toy and HUD
reported zero allocations. Vulkan host ticks measured 1,040 B/frame both
before and after the work, versus zero on D3D12. The WARP thresholds
(RMSE ≤ 2, SSIM ≥ 0.98) are context, not approved hardware tolerances.

The Windows ARM64 `all-native` probes passed 3/3. Packaged Sprout rest,
pins, clay and jelly PNGs matched the development PNGs byte-for-byte **on
each backend**. The cook took 4,456.7 ms versus a proposed 5,613.5 ms.
The player used one face pipeline and seven variants per backend, matching
the proposed counts. The archive was **887,454 bytes** versus **189,014**
proposed (4.70x). This comparison does not isolate the cause of the size
difference. The [budgets](../../tests/_release-evidence/budgets.json) remain
unapproved; the capture run does not establish a frame-time budget.

## Consequences and sustain boundary

**M5 decision:** keep the Windows authoring API stable and prioritize
compatibility fixes over another material feature wave. Do not certify the
whole subsystem yet. The local Fedora WSL Vulkan probe timed out and its
SDK did not match the pinned version; headless Edge exposed no WebGPU
adapter. Native Linux and browser evidence, reviewed budgets and named
maintenance owners are still required. Track those independently of new
renderer work in the [release backlog](../../TODO.md#shader-sdk-release-evidence).

The cost is a versioned semantic contract and a larger conformance matrix.
Prefer a small supported set with explicit errors over accepting arbitrary
C# or promising every combination. Reject copying pass templates into game
libraries, converting every helper into graph nodes, and using a runtime
compiler to hide missing variants. Each would transfer engine responsibilities
back to material authors.

After M5, move **surface authoring, standard material deformation, lighting
response integration, binding and shader delivery** to maintenance for the
documented matrix. Require a named owner, compatibility tests, published
limitations and reviewed budgets for each before marking it complete. Keep
bug fixes, performance work and backend conformance active. Reopen design
only for a demonstrated production gap.

### Final forward lighting

A per-light response cannot draw a coloured shadow boundary: the renderer
multiplies visibility after that response. A Standard material can instead
pair `[SurfaceEvaluator]` with `[SurfaceLighting]` (not `[LightEvaluator]`).
The optional `hasSurfaceLighting` schema-5 flag selects a forward-only
composition, returning final linear RGB on both backends. The graph bridges
the same vertex colour, UV sets, world position and custom rows to both
functions, but the second reads the evaluated base colour, normal and
roughness without sampling the material twice. The engine retains shadow
sampling, local light selection, irradiance, coverage and fog. Existing
contracts omit the flag and retain their original behaviour.

This is not feature parity with another engine. It does not freeze the shader
language, lighting algorithms, GI, virtual geometry, render graph, editor or
future offline rendering. The next renderer initiative should be able to
change how light is transported without rewriting ordinary material assets.
