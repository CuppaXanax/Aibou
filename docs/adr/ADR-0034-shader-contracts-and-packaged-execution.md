# ADR-0034: Typed shader contracts and guaranteed packaged execution

## Status

Accepted direction. Implementation open. **Finish waves S1-S6 before starting
the next major engine refactors.** The [delivery plan](#delivery-plan) is the
checklist of record. An accepted ADR is not evidence that a wave has shipped.

Amends [ADR-0028](ADR-0028-package-first-game-toolchain.md) on shader discovery,
backend selection and runtime archive ownership. Retain the package-first SDK,
build-only DXC, strict publish checks and ordinary content delivery.

## Decision

**For every supported choice the standard game API can make, publishing must
produce a compatible shader program or fail with an actionable diagnostic.**
The first draw is too late to discover missing coverage.

Authors specify algorithms, material behavior, rendering intent, legal runtime
choices and supported deployment backends. Aibou derives entry points, physical
bindings, permutations, profiles, artifact formats and package lookup. The same
C# math must remain callable on the CPU. No game code runs during discovery.

This is a closed-world guarantee, not a promise to predict arbitrary C#.
Unbounded graph construction, arbitrary compiler defines and downloaded shader
code belong to an explicit dynamic-compilation API. That API requires an
opted-in compiler and is unavailable in standard packaged mode. A standard
project using an undeclared dynamic choice must get a build error, not a
warning, a guessed variant or an implicit compiler dependency.

## Why this is still open

The existing generator, module request factory, SDK assembly discovery and
archive replay already cover standalone default entries. Keep those gains.
They do not establish the following guarantees:

| Observed boundary | Evidence in the current tree | Failure to prevent |
|---|---|---|
| Runtime and cook register passes separately | `ShaderLibrary.RegisterBuiltInSurfaceShader` and `BuiltInMaterialShaderCatalog.CreateShader` repeat seven pass descriptions. | A pass changes in one registry only. |
| Draw state adds features after material import | `GeometryPassDispatcher` adds skinning and morph flags; `MaterialInstance.GetPermutationKey` merges them. `ShaderSet.EnumeratePipelineVariants` starts from material features. | A material works on a prop but its animated draw requests an uncooked key. |
| Platform stands in for backend | `ShaderArchiveCooker.CookCoreAsync` chooses DXIL for Windows. ClayFace also supports Vulkan on Windows. The Jam host opens its own archive. | A valid Windows package lacks SPIR-V or silently starts a development compiler. |
| Metadata is incomplete | `ShaderTranslator` unions entry requirements; `ShaderGenerator` writes an empty standalone descriptor for templates. `GameShaderManifest` reconstructs entries, not compositions or binding layouts. | An advanced sibling excludes a portable entry, or a custom surface exists only at runtime. |
| Pipeline and shader describe the same interface twice | `FacePass` repeats stage names, chooses `RhiBindingModel.Post` and casts `Pose` to words for slot zero. Backend layouts are independently maintained. | A layout change compiles but binds the wrong data. |
| Encoding is not validation | `PrecompiledWgslShaderCompiler` checks a declaration pattern and encodes UTF-8. `ShaderVariantCache` can substitute the standard surface for a missing web surface. | Invalid or unintended shader code reaches the browser. |

These are structural gaps. A successful standalone archive lookup, a development
capture or a green software-adapter smoke test alone does not close them.

## Contract and ownership

1. **Declare once.** `Aibou.Shaders` owns backend-neutral contract types, not
   RHI handles. Roslyn emits typed entry, program, surface and binding accessors
   plus a versioned, deterministic descriptor. One schema defines both the
   writer and reader. Describe stage I/O, reachable resources and capabilities,
   layouts, dependencies, legal variant axes and compositions. Distinguish a
   template or include from a standalone program explicitly. Stable asset IDs
   support serialization and rename migration; paths are internal diagnostics
   and include-resolution details, never author-facing shader references.
2. **Link once.** A shared, device-independent resolver below the runtime and
   cooker consumes contracts, pass intent, material and draw features, renderer
   settings, backend and capability tier. It validates interfaces, selects an
   implementation and returns a normalized program key, required layout and
   stage requests. Neither the cooker nor a render pass reimplements these
   decisions. Hardware requirements are not material feature flags. Compute
   requirements from the selected entry's transitive dependencies plus explicit
   shared requirements, not unrelated siblings. Emit separate reachable code
   where a backend cannot parse an unused implementation.
3. **Plan every legal variant.** Runtime selects one member of the same finite
   domain the cooker enumerates. Derive choices from content and declarations;
   when attachment is unknown, include all legal draw modes. Normalize before
   deduplication. Include explicit fallbacks as real programs. Never prune a
   legal variant to meet a size budget; report the expanding axis and fail the
   budget gate. A capture checks the plan, it does not define it.
4. **Lower at the backend.** The RHI maps logical resources to compatible shared
   layout families or a validated general layout. Generate typed uploads and
   verify field offsets, stride, alignment, stage visibility, resource access
   and per-device limits. Preserve explicit low-level RHI APIs for engine work.
   Keep blend, depth, culling and attachment intent separate from program
   identity; pipeline state may vary without recompiling a shader.
5. **Package by backend, not OS.** One application deployment declaration drives
   SDK cooking and host selection. A Windows game supporting D3D12 and Vulkan
   receives both DXIL and SPIR-V; single-backend games pay for one. WebGPU
   receives validated WGSL. DI supplies the active backend's archive in packaged
   mode, with no compiler fallback. The browser still creates native pipelines.
   Reject incompatible device tiers or stale layouts before rendering.
6. **Resolve by identity.** Persist a versioned program key covering semantic
   entry composition, normalized choices, layout and dependency fingerprints,
   backend and effective profile. Record compiler/toolchain inputs in the cook
   cache. Exclude debug labels, absolute paths and transient numeric IDs.
   Packaged lookup must not require source text, preprocessing or reflection.
   Development uses the same key; hot reload stages all affected programs and
   layouts before swapping, retaining the previous working set on failure.

### Intended game API

Illustrative names, not shipped signatures:

```csharp
var pipeline = pipelines.CreateGraphics(
    Face.Pass, GraphicsState.Fullscreen, device.BackBufferFormat);

cmd.SetPipeline(pipeline);
Face.Bindings.SetC(cmd, in pose);
cmd.DrawInstanced(3);

var paint = MaterialTemplate.From(CartoonPaint.Surface)
    .WithPass(ShaderPassId.Outline, InkOutline.Pass);
```

Infer `.Pass` only for an unambiguous stage combination. For a shared vertex
shader with several pixel entries, generate typed entries and require a
declarative pairing, for example `Lighting.Entries.FullscreenVS` with
`Lighting.Entries.SkyPS`. Do not pick by method order or naming convention.
Material composition that affects shipping must be represented in generated
metadata or serialized assets, not recovered by executing a builder at cook time.

## Delivery plan

**Estimate: six GPT-6 Luna swarms, 25 agent assignments, at most five concurrent
agents.** A swarm is one coordinated wave, not a time estimate. Each numbered
task below is one independently owned lane. One continuing integration owner
freezes shared signatures and fixtures before dispatch, owns shared files and
API ledgers, integrates the lanes and records evidence. Reuse that owner across
waves; it is not counted in the 25 assignments.

| Wave | Luna agents | Depends on | Required handoff |
|---|---:|---|---|
| S1 | 4 | Current shader changes | Reproducers and a compiler-free dual-backend package |
| S2 | 4 | S1 | Versioned contracts and typed references |
| S3 | 4 | S2 | One resolver and finite variant plan |
| S4 | 5 | S3 | Checked, generated resource bindings |
| S5 | 4 | S4 | Cookable custom materials and graphs |
| S6 | 4 | S5 | Migrated consumers, enforcement and release evidence |

Start S1 immediately by isolating the existing shader changes from unrelated
work, recording the current clean-package baseline and landing failing
reproducers with their fixes. No parallel competing public API designs. Each
wave lands as a reviewable, green change; do not start the next against an
unmerged contract. If a gate fails, fix it in that wave. Record the revision,
commands, results and artifact links beside the wave's exit gate.

### S1. Make existing games safe to ship

**Player:** I can select either supported graphics backend on a clean Windows
machine and animate a character without a missing shader.

**Developer:** I publish through the SDK without registering a compiler or
maintaining separate runtime and cook pass tables.

- [x] **S1.1 Runtime/catalog:** Replace the duplicate built-in pass lists with
  one factory. Compare stage sets, optional stages, required features and
  surface selection for all seven passes in both consumers.
- [x] **S1.2 Variant coverage:** Reproduce one material on static, skinned,
  morphed and combined meshes, including pre-skinned draws. Cover the bounded
  draw flags through existing normalization. Check shadow, depth and outline
  as well as forward; do not require hand-written extras.
- [x] **S1.3 SDK/cooker:** Derive a backend set from one deployment declaration.
  Package backend-indexed artifacts, validate each target, and make missing
  required outputs fail publishing. Preserve single-backend defaults.
- [x] **S1.4 Host/fixture:** Install packaged archive selection through DI.
  Remove manual archive wiring from Jam. Prove the actual published ClayFace
  executable uses the selected archive in both launch modes, not just a test
  consumer that opens the archive.

**Exit:** A clean NuGet consumer and ClayFace run with no DXC, source tree or
developer cache. Run ClayFace normally and with `--vulkan`. Removing either
required artifact fails verification. Replay every fixture draw key from the
package without fallback. Keep these regressions through S6.

**S1 evidence (`c325091`):** Published the unmodified ClayFace sources outside
the checkout using locally packed `Aibou.Sdk` and runtime packages, a fresh
NuGet cache and `dotnet publish -c Release -r win-arm64 -p:AibouPublishAot=false
-p:AibouSelfContained=false -p:PublishTrimmed=false`. With no DXC in the
payload or search path, `Aibou.ClayFace.exe --capture` and `--capture --vulkan`
rendered matching rest, pinned, clay and jelly frames. Temporary captures were
discarded after inspection. Removing `shared.pak` before a cached `win-x64`
publish failed with `AIBOU1099`. Regression fixtures:
[draw replay](../../tests/Aibou.UnitTests/ShaderSetCookerTests.cs),
[backend selection](../../tests/Aibou.UnitTests/PackagedShaderArchiveHostTests.cs)
and [package verification](../../tests/Aibou.IntegrationTests/ContentCookerTests.cs).

### S2. Replace paths and strings with typed contracts

**User:** Renaming a shader cannot silently change which effect I see.

**Developer:** I select a generated pass or entry with IDE completion and get
a compiler diagnostic for an invalid composition.

- [x] **S2.1 Schema:** Define versioned identities, stage signatures, resource
  descriptors, dependencies, variant domains and explicit module kinds.
  Provide compatibility rules and deterministic round-trip fixtures.
- [x] **S2.2 Generator:** Emit typed entries, inferred single passes, explicit
  multi-entry compositions and surface references. Preserve CPU-callable math.
  Diagnose ambiguous pairs, incompatible stage I/O and duplicate stable IDs.
- [x] **S2.3 Discovery:** Consume the schema from game and library metadata
  before trimming/AOT. Reject missing or incompatible descriptors. Verify
  clean build, incremental edit, removal, direct cook and no-build publish.
- [x] **S2.4 Rendering:** Introduce typed pipeline and material entry points.
  Migrate the shared built-in catalog, ClayFace and a multi-entry lighting
  example. `ShaderAsset.SetPass(ShaderPassId, ShaderPassSource)` remains as an
  obsolete compatibility adapter; remove it with the other path/string APIs in
  S6.1.

The rendering API accepts generated `ShaderProgramReference` and
`ShaderSurfaceReference` values. A `MaterialTemplate` resolves a surface
through `IShaderSurfaceResolver`; `.WithPass` clones the template using a
generated typed program. Contract source paths and entry names are resolved
inside Rendering rather than repeated by game or catalog consumers.

**Exit:** A single-pass, multi-pass, compute and template fixture round-trip
through the same schema. Wrong-stage and ambiguous programs fail at build.
No pass paths or stage strings in the migrated game code.

**S2 evidence (`5513fd8`, `4ea4346`):** The Release ClayFace build and all
seven material templates use inferred `.Pass` references. Lighting and
visibility-buffer shaders declare their ambiguous graphics pairings. The
[generator fixtures](../../tests/Aibou.UnitTests/ShaderGeneratorContractTests.cs)
compile consumers and reject duplicate IDs, wrong stages, ambiguous pairs and
incompatible interfaces. The [discovery fixtures](../../tests/Aibou.IntegrationTests/ContentCookerTests.cs)
cover standalone entries, templates, includes and inline libraries.

An isolated `dotnet publish -c Release` of a game referencing a shader library
produced the same two archive keys as S1. After changing the library's thread
group size, `dotnet msbuild -t:AibouCookContent -p:Configuration=Release`
changed only its key. `dotnet publish -c Release --no-build` preserved the
edit; removing the library shader and publishing left only the game's key.
The packaged ARM64 ClayFace `--capture` runs from S1 were repeated with
`Face.Pass`; all eight frames matched visually across backends. Temporary
packages and captures were discarded.

### S3. Link and plan once

**Player:** A supported quality change or hardware fallback never selects a
missing program or silently substitutes a different material.

**Developer:** I declare allowed choices once and can inspect why a variant
was included, excluded or rejected.

- [x] **S3.1 Linker:** Centralize pass composition, stage selection, include
  resolution and minimum-profile policy. Replace mirrored mesh, shadow and
  optional-stage branches in `PipelineVariantCache` and `ShaderSetCooker`.
- [x] **S3.2 Capabilities:** Split reachable entry implementations. Test a
  portable entry beside a wave-only entry, explicit fallback chains, missing
  implementations and tier boundaries. Remove silent standard-surface fallback.
- [x] **S3.3 Planner:** Model finite quality, material, mesh, pass and hardware
  choices. Fold S1's coverage into the shared planner. Emit a reason and count
  per axis, deduplicate equivalent programs and reject unbounded standard use.
- [x] **S3.4 Archive:** Use the same versioned key for runtime, cooking,
  coverage comparison and invalidation. Replace source hashing on packaged
  lookup. Detect stale schema, layout, target and dependency changes.

**Exit:** Enumerate the legal domain of small fixtures independently and
compare it with the plan and archive. Every runtime key resolves; deliberate
omissions fail. Identical inputs under unrelated checkout roots produce
byte-identical archives. Changing a debug label does not recook bytecode.

**S3 evidence:** The [planner fixtures](../../tests/Aibou.UnitTests/ShaderVariantPlannerTests.cs)
independently enumerate the five axes and compare the twelve legal shadow
stages (four draw modes, opaque vertex only, cutout vertex and pixel) with
both the plan and a cooked archive. Replay uses an empty source provider.
Removing cutout quality makes all eight cutout requests fail. The DXC graph
matrix also rejects a pixel stage on opaque shadows.

Schema 2 records explicit fallback IDs. The generator emits per-entry artifacts
and fingerprints; pre-trim discovery reads the same constants. Device tests
exercise wave and portable implementations, including fallback defines.
[Archive tests](../../tests/Aibou.UnitTests/ShaderVariantCoverageTests.cs)
cover stale keys, backend separation, reordered defines and label-only cache
hits. Separate content roots produce byte-identical archives. Typed generated
and built-in material requests use `program:v1` keys. Explicit low-level
source requests and manually assembled passes without contract metadata retain
their compatibility paths; they are not the standard game API.

A fresh local SDK feed and isolated NuGet cache published ClayFace for Windows
ARM64. With compiler paths unavailable, D3D12 and Vulkan rendered matching
rest, pinned, clay and jelly captures from the dual-backend package.

### S4. Generate the CPU/GPU binding contract

**User:** Changing backend does not corrupt poses, textures or lighting.

**Developer:** I pass typed data without choosing slots, physical layouts,
registers or `MemoryMarshal` casts.

- [x] **S4.1 Generator:** Generate typed setters and layout assertions for
  constants, buffers, textures, samplers and writable resources. Diagnose
  overlapping slots, incompatible types and invalid access.
- [x] **S4.2 D3D12:** Map layouts to root signatures and descriptors. Verify
  root budgets and select an upload-buffer path for larger constant blocks.
- [x] **S4.3 Vulkan:** Map the same layouts to descriptors and push constants;
  check alignment, range limits and resource visibility.
- [x] **S4.4 WebGPU:** Drive bridge layouts and bind groups from the contract.
  Run semantic WGSL validation during cooking and exercise real browser
  pipeline creation, including invalid-layout fixtures.
- [x] **S4.5 Consumers:** Migrate ClayFace, GPU drawing and representative
  mesh/compute passes. Measure post-warmup allocations, binding costs and
  pipeline counts against the S1 baseline.

**Exit:** Known-value GPU readbacks agree with CPU layouts on each backend.
Boundary-sized and oversized constant blocks behave as specified. Generated
binding calls allocate 0 B per steady-state frame; measure host costs separately.
ClayFace retains CPU picking and visual parity without manual binding knowledge.

**S4 native evidence:** The [readback probe](../../tests/Aibou.IntegrationTests/ShaderBindingReadbackTests.cs)
checks two draws with distinct values in the last word of a 272-byte block,
plus sampled GPU drawing. D3D12 reserves at most 64 root DWORDs, spills to
aligned uploads and rejects blocks above 64 KiB. Vulkan uses descriptors for
generated uniform blocks and push constants for SPIR-V declaring a push block.
Both backends reject short writes. A warm Release run measured 293 ns (D3D12)
and 708 ns (Vulkan) per setter, 0 managed bytes over 256 calls each. These
are local observations, not timing budgets; S1 recorded no setter timings.
Shader-only `[ArrayLength]` storage has no blittable CPU counterpart: AIBOU097
explains why that block has no generated setter.

Repeated the S1 external `win-arm64` publish with fresh packages and no DXC
in the player or search path. ClayFace still creates one face pipeline for
all looks. CPU picking and both pin gestures passed, and all eight PNGs
matched their pre-S4 backend baselines byte-for-byte. Toy/HUD allocations
remained 0 B/frame; host ticks measured 0 B/frame on D3D12 and 1,040 B/frame
on Vulkan (previously 1,088). GPU drawing and mesh skin-cache compute also
use generated setters.

**S4 browser evidence:** Headless Edge with WebGPU enabled ran the
[production probe](../../tests/Aibou.Production.Browser/Program.cs). The same
272-byte payload produced `0xFFBF8040` without GPU validation errors, and the
invalid bind-group fixture was rejected. Cooking validates WGSL with Naga
31.0.1; invalid WGSL and a missing validator both fail before packaging.

### S5. Make surfaces and graphs first-class shipping assets

**Artist:** A custom surface keeps its shading, shadows and outline in a
published build, including on animated meshes.

**Developer:** I provide a surface and override only the passes I intend to
change. I do not reproduce the standard renderer's pass family.

- [x] **S5.1 Surfaces:** Generate standard pass-family compositions and typed
  override contracts. Check attachment, vertex and surface compatibility.
- [x] **S5.2 Graphs:** Serialize bounded graph definitions, parameters,
  texture slots and dependencies. Feed the same graph to both paths without
  running arbitrary game code. Diagnose runtime-only construction.
- [x] **S5.3 Content:** Resolve custom material IDs from game and library
  contracts alongside built-ins. Include legal profile transitions, material
  overrides and affected mesh combinations in the plan.
- [x] **S5.4 Reload:** Invalidate by dependency, stage replacements, preserve
  the last good pipelines on failure and release superseded GPU resources.
  Verify with an animated custom material and a custom outline.

**Exit:** Publish and replay a non-built-in surface and graph without manual
source overrides or extra shader requests. Exercise profile changes, shared
materials, successful reload and rejected incompatible edits.

**S5 evidence:** Published a separate `win-arm64` game against a fresh SDK
feed and NuGet cache using the S1 deployment settings. Its only shader
configuration enabled the default 3D passes and disabled probe GI. The
[custom outline](../../tests/Aibou.IntegrationTests/PaintedOutlineShader.cs)
declared no logical path. A separate exporter wrote a parameterized ceramic
graph. With no DXC in the payload or search path, each backend created 24
pipelines: two materials, forward/shadow/outline, and static, skinned, morph
and combined geometry. Adding a direct runtime graph registration to the
game failed `dotnet publish` with AIBOU099.

The [package regression](../../tests/Aibou.IntegrationTests/ContentCookerTests.cs)
resolves both authored material files, exercises the skinned cutout shadow
after a profile change and checks pipeline reuse. [Profile tests](../../tests/Aibou.UnitTests/MaterialShaderTests.cs)
cover shared materials and restoration. [Reload tests](../../tests/Aibou.UnitTests/HotReloadCoreTests.cs)
exercise dependency selection, successful swaps, partial-stage cleanup and
rejection of incompatible parameter layouts without losing live pipelines.

### S6. Remove bypasses and make the guarantee permanent

**Player:** The package I receive is the one that was verified.

**Developer:** A future refactor cannot accidentally restore a second shader
pipeline or require backend knowledge in ordinary game code.

- [x] **S6.1 API migration:** Migrate remaining engine consumers, templates,
  samples, demos and benchmarks. Remove standard path/string overloads and
  temporary adapters. Publish the migration map and update API baselines.
- [x] **S6.2 Guardrails:** Enforce the standard/advanced boundary with
  analyzers and layering tests. Reject game-side artifact selection, physical
  binding duplication, undeclared variants and packaged compiler registration.
  Keep explicit low-level compiler and RHI tests.
- [ ] **S6.3 Package CI:** Install the packed SDK outside the checkout. Cover
  direct cook, normal publish, no-build publish, trimmed/AOT consumers and
  compiler-free replay on Windows D3D12 and Vulkan, Linux Vulkan and browser
  WebGPU. Check shader-only games, referenced libraries and negative cases.
- [ ] **S6.4 Release evidence:** Compare ClayFace rest, stretch/pin and look
  modes; animated material, mixed-capability compute and browser fixtures.
  Record pixel tolerances, allocations, variant counts, archive size, cook
  duration and pipeline counts. Set reviewed regression budgets in CI.

**S6 evidence and remaining gates.** The [migration map](../jam.md#s61-api-migration-map)
distinguishes generated entry and program references from diagnostic labels.
The SDK ships [AIBOU083-AIBOU086](../diagnostics.md) alongside the shader
generator. The [installed consumer](../../tests/packaged-sdk/README.md)
exercises these diagnostics and AIBOU099 outside the engine checkout.

The [package workflow](../../.github/workflows/shader-sdk-package-ci.yml)
publishes one feed for all four jobs. Replay must resolve the referenced
library from the cooked package, not a compiler on the host. A clean
`cook --force` must also work before any cook stamp exists. The Windows
Vulkan case exercises a UI-only render graph: its clear pass must bind the
back buffer before clearing it.

For [release evidence](../../tests/release-evidence/probes.json), compare
each ClayFace pose with its development capture on the same backend. Count
the variants in both slices but the shared archive bytes only once. The
allocation budget measures the toy and HUD; the observations also retain
whole-host costs. Only the engine NPR fixture supplies RMSE and SSIM.
Run `scripts/Propose-ReleaseBudgets.ps1 -FixtureRoot <merged-run>` on the
merged report, review the measured baselines and tolerances, then commit
the reviewed budgets. A partial report or an unreviewed proposal blocks
release.

Local Windows ARM64 evidence: D3D12 WARP and native Vulkan replayed
normal, no-build, trimmed and NativeAOT players without a compiler or a
hand-authored shader manifest. Hardware WebGPU in Edge rendered 2,304
fixture pixels in each of the three browser publishes. All eight ClayFace
captures matched the pre-migration PNGs byte-for-byte. The seven measured
scenarios seeded [proposals](../../tests/release-evidence/budgets.json),
not approved limits. Native Linux Vulkan and review of repeat measurements
on the release runners remain open. Keep the refactor hold.

**Exit:** All prior gates run against the final API and installed SDK. Use
[ADR-0033](ADR-0033-golden-image-tests.md) for engine-owned image comparisons;
keep game smoke captures separate. Software-only runs do not certify native
Vulkan or browser behavior. A missing required runner is an open gate, not a
pass. Only then mark this initiative complete and release the refactor hold.

## Consequences and rejected alternatives

- Cooking a finite superset can cost more than capturing a playthrough. Accept
  measurable cost for correctness; use reachability and deduplication rather
  than making players discover missed variants.
- Typed references alone would leave two independent planners. Capturing
  gameplay alone would miss unvisited paths. Compiling on a packaged miss
  would hide the defect and violate the deployment contract. Reject all three.
- This is a breaking authoring migration, not a backend rewrite. Preserve
  optimized RHI implementations, existing C# math, stage emitters and graph
  tooling. Rebuild incompatible cooked content with a clear version diagnostic.
- A future backend or hardware feature must add a capability mapping, lowering,
  package representation and conformance fixture. It must not require a new
  target switch in ordinary shader declarations.
