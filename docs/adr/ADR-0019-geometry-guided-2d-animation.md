# ADR-0019: Geometry-guided rotoscoping and 2D animation

**Proposed.** This is a production design, not a claim of shipped support.
[MQ](../../M1.REFACTOR.PLAN.MD), [programmable virtual production](ADR-0018-virtual-production.md)
and [unified PBR/NPR rendering](ADR-0008-unified-pbr-and-npr-rendering.md) remain binding.

## Context

A production can already stage a rigged actor, record a performance and direct
a camera in 3D. Rendering that scene to a color movie and tracing it discards
the identities, poses, surface positions and visibility the engine already knows.
Conversely, using a toon shader as the final drawing preserves geometry even
when an animator wants to break it for a better pose.

We want to change a performance, costume or camera without starting the shot
over. We also want an animator to be able to draw a hand too large for one
exposure, remove a technically correct line, or replace the entire pose.

## Decision

**Use 3D as construction, not as the authority over the final drawing.** Evaluate
the performance and camera together, publish registered geometry and rig data,
derive editable 2D guides, then apply authored drawings and corrections. Make
the final image reproducible from saved inputs without an editor, a generative
image or video model, or a running agent.

```text
Rig + performance take + authored motion + camera edit
                  |  evaluate at a sequence sample
                  v
       Projected rig + requested geometry passes
                  |  visibility and correspondence
                  v
       Construction guides + candidate lines
                  |  exposure sheet + drawing decisions
                  v
       Rough keys -> corrections -> clean cels
                  |  material regions + shadow decisions
                  v
       Paint -> composite -> preview / movie / image sequence
```

Each boundary is inspectable through C# and headless automation. An artist or
agent can review a sheet, edit the data and request another render. Store the
decision, not a prompt that must be run again. A standalone 2D host can start
from saved construction or hand-authored cels without a 3D runtime.

## What exists and what must change

| Area | Reuse | Required work or limit |
|---|---|---|
| Actor and performance | VRM import, glTF assets, `HumanoidAvatarMap.FromMixamo`, `VrmaRetargeter`, ControlRig, IK, spring bones, [VMC/OSC recording and replay](../animation-motion-capture.md) | Validate skeleton, rest pose, scale, root motion and expression mapping. A bone preset is not an FBX importer; a retargeter is not a binary `.vrma` reader. Prove each input path separately. Start with a supported mannequin; keep native conversion optional. |
| Layout | [Cinematics](../cinematics-wave1.md), timeline curves, shots, camera rigs, fixed-step reconstruction | Bind actor, secondary motion and evaluated camera to the same sample. Bake or replay live input before offline export. |
| Rendering | Existing render graph, deformation history, depth, motion vectors, MToon, edge outlines and pure C# shaders | Expose registered data for skinned and morphed geometry. Internal textures are not an export contract. |
| Output | [Movie jobs](../movie-export.md), capability negotiation, resume manifests, PNG and HALF EXR | The avatar evaluator currently advertises beauty only. Naming a job `depth` does not produce depth. Add actual providers and lossless data formats where necessary. |
| Drawing | [Editable vector documents](../animation-vector.md), [trace](../vector-trace.md), [paint](../vector-paint.md), [inbetweens](../vector-inbetween.md) and [inspection](../vector-inspection.md) | Add semantic construction, stable line selection, raster pencil cels, correction layers and dependency-aware revision. A raster drawing must not require vector fitting. |

## Registered capture

Request only the channels needed by the shot. The prepared plan declares the
provider, format, resolution, coordinate conventions and lifetime of each.
Validate the entire request before writing output. All passes for a sample
share a shot, camera, viewport, projection, deformation state and sample time;
multiple jobs must not advance the simulation multiple times.

| Channel | Use and interpretation |
|---|---|
| Beauty and coverage | Registration reference, mattes and lighting review. Preserve coverage separately from identity. |
| Linear view depth | Compare surfaces in documented scene units; distinguish uncovered pixels from distant geometry. |
| View or world normals | Find changes in form. Declare space and distinguish geometric from shading normals so texture detail need not become ink. |
| Actor, body-region and material IDs | Isolate people, distinguish overlapping limbs and seed paint regions. Use stable authored identities and a versioned lookup, not draw order. Mark unmapped regions unknown. |
| Motion vectors | Relate adjacent source samples, including camera and deformation motion. Declare direction, units and validity. Reject history at cuts, disocclusions or identity changes. |
| Projected bones, joints and facial landmarks | Supply editable screen positions, depth and visibility with stable rig IDs. Mark visible, occluded, out of frame or unavailable; never invent a missing joint. |
| Surface coordinates and curvature | Anchor markings and suggest folds or accents. Validate UV seams and topology changes; curvature is a candidate, not a mandatory line. |
| Shadow classification | Separate light and shadow regions for material-specific cel paint, independent of the beauty grade. |
| Optional draw-through | Show obscured rig construction or isolated geometry in a separate guide. A nearest-depth buffer cannot recover hidden surfaces. Never leak guides into final ink. |

Use a defined unjittered construction sample for discrete labels and landmarks.
Do not blur, tone-map, temporally average or interpolate IDs. Preserve exact
integer labels in an appropriate attachment or sidecar; HALF color output is
not a general integer store. Validate the projection against visible edges,
including lens shift, crop and delivery scaling. Separate camera motion from
actor motion when measuring arcs. A flat reference clip may supply timestamped
images and annotated landmarks instead; mark inferred depth and hidden anatomy
as estimates rather than presenting them as captured geometry.

## Drawing and finishing stages

The stages are reviewable products, not mandatory service or assembly boundaries.
Each can be inspected alone, over the source, or with every guide switched off.

| Stage | Output and review decision |
|---|---|
| Layout | Stage the rig, lens, cuts, contacts and camera travel. Approve framing and screen direction before drawing. |
| Atari (construction) | Project the line of action, joint chains, oriented head, ribcage and pelvis volumes, perspective and motion arcs. Review overlap with hidden construction toggled. |
| Rough genga (key poses) | Draw expressive silhouettes and anatomy over optional blue guides. Use pressure-sensitive raster pencil, textured paper and onion skins. Judge the action without the model visible. |
| Genga (key animation) | Approve poses, breakdowns, spacing and exposures. Select which forms deserve lines; omit noisy creases and allow deliberate perspective cheats. |
| Sakkan (supervising corrections) | Compare construction under corrected ink. Adjust proportions, gaze, cheek, jaw and silhouette, or replace a drawing. Retain both the guide and the approved revision. |
| Douga (cleanup and inbetweens) | Clean selected lines, author missing drawings and explicitly handle emergence, disappearance and topology changes. Hold a pose when another drawing adds no information. |
| Shiage (ink and paint) | Apply line weight, palette, region fills, underpaint and shadow shapes. Keep glass, hair, cloth and skin independently correctable. Inspect for leaks and flicker. |
| Satsuei (compositing) | Combine cels, environment, atmosphere, effects and grade. Review native-size frames and real-time playback, then publish through existing movie and media facilities. |

### Timing, line continuity and correction ownership

* Keep **source sample**, **drawing identity** and **output exposure** distinct.
  Use ADR-0018 rational time and half-open ranges. Allow several exposures to
  reuse a drawing and different layers to run on different cadences. For example,
  hold a face for eight frames while the feather settles on twos and the camera
  continues on ones. Declare whether a held layer is screen-locked or follows
  a layout transform; never silently resample its pose.
* Prefer actor and surface identity, visibility and landmark correspondence
  over nearest screen distance. Rank silhouette, overlap, feature and crease
  candidates separately. Use bounded history and explicit birth/death decisions
  to suppress chatter without dragging old ink across newly revealed surfaces.
  Seed pencil grain by drawing and stroke identity, not playback frame.
* Keep generated guides, editable strokes or raster tiles, and approved overrides
  separate. Address corrections by shot, actor, layer, drawing and source revision.
  Support a local landmark offset, stroke suppression or replacement, a paint
  mask, or a complete redraw. A one-exposure smear gets its own drawing rather
  than mutating every use of a held cel.
* A palette edit invalidates paint and downstream composites, not motion.
  A lens or pose edit invalidates affected projections, visibility and dependent
  history. Carry forward only compatible corrections; flag ambiguous anchors
  for review with old and new guides. Never overwrite approved artwork on rebuild.
  Preview may show stale work explicitly; final publication requires resolution.

## Workstreams and dependencies

These are ownership boundaries, not six new frameworks. Confirm assembly edges
against the existing layering tests before adding projects.

| Stream | Owner and deliverable | Depends on |
|---|---|---|
| A. Geometry capture | Optional rendering/movie adapter: pass recipes, projected rig snapshots, typed readback and capability failures | Existing animation, rendering and movie contracts |
| B. Structural rotoscoping | Standalone animation authoring: registered landmarks, volumes, visibility, reference annotation and arcs | A's data contract or hand-authored fixtures, not its renderer |
| C. Procedural ink | Drawing/animation: silhouette and feature candidates, line hierarchy, correspondence and temporal review | A/B data; reuse existing outline and trace work |
| D. Raster animation | Standalone drawing: pressure, brush dabs, grain, erasure, editable raster cels and onion skins | Existing drawing and frame ownership; independent of A-C |
| E. Animation direction | Animation authoring: exposure mapping, overrides, comparison and rebasing | B and existing cel contracts; consume C and D optionally |
| F. Production automation | Host/movie integration: batch plans, incremental output, diagnostics, proof sheets and resume | Existing scheduler and manifests; integrate A-E as available |

Begin with a synthetic registered frame and an exposure/revision fixture so
B, D and the review harness can proceed before GPU capture is complete. Prove
one end-to-end shot before expanding importer or brush coverage. Keep generic
APIs, synthetic fixtures and runnable samples in Aibou. Character assets,
art-direction recipes, private studies and agent briefs belong in an external
production workspace. The engine must build and run without that workspace.

## Runtime and platform constraints

* Managed-first .NET 11 and NativeAOT; use generated metadata or typed accessors,
  prepared immutable plans and existing publication phases. Preserve the last
  valid plan on failure. No new clock, render graph, job scheduler or shader language.
* Keep ECS, standard 3D rendering and native plugins optional. A bare rendering
  host pays for no unused captures. Playback, brush submission and live queues
  must allocate zero steady-state managed bytes after warmup. Budget and measure
  offline authoring, capture, encoding and cache storage separately.
* Borrow transient attachments only in their valid phase. Copy into owned staging
  before crossing a queue or await. Bound pending frames and bytes; apply offline
  backpressure or report live loss. Drain on cancellation and retire GPU resources
  after the last fence, including host disposal, resize and plan replacement.
* Reconstruct from a compatible checkpoint or deterministic preroll for seeks
  and resume. Cache keys include source and correction revisions, camera, sample,
  recipe, provider and relevant history. Reset at cuts. Reject incompatible resumes.
* Test desktop and browser capability matrices. Browser hosts may consume baked
  data without native importers, UDP or process encoders. Reject unavailable
  attachments, readback formats and transports explicitly; never return a beauty
  image, empty guide or fabricated pose in place of a requested channel.

## Pilot and acceptance

Use a redistributable rigged mannequin or synthetic fixture. Walk into frame,
stop and turn toward the lens, reach toward it, change expression, then turn
away as the camera moves. Include self-occlusion and a cut. Produce seven
registered views: conventional 3D, anatomical construction, rough blue pencil,
black ink, flat color, cel shading and animator-corrected cels.

1. **Registration:** compare projected joints, silhouettes and depth ordering
   against known geometry. Exercise cropped hands, crossing limbs, morphs and
   two actors sharing a material. Verify exact ID round trips and no stale ink
   after disocclusion. Publish overlay, isolation and difference images.
2. **Direction:** hold timing constant while correcting a breakdown, then retime
   the approved drawings independently. Demonstrate a single-exposure enlarged
   hand, torso compression, delayed hair and a replacement smear. Check that
   unaffected drawings remain unchanged and held raster marks do not boil.
3. **Reuse:** change the camera, replace the performance, then change only the
   costume palette. Report reused, rebuilt and review-required drawings for each.
   Compare incremental and clean output. Reopen the baked shot in a 2D-only host.
4. **Reproducibility:** compare uninterrupted, reverse, shuffled seek and resumed
   results. Require exact timing, IDs and deterministic fixture hashes; document
   tolerances for backend-dependent floating-point images. Inspect silhouettes,
   line continuity, facial appeal and contact timing at speed as well as in stills.
5. **Scale:** run the same scene with procedural background actors, selectively
   corrected supporting actors and a hero with bespoke keys. Record preparation
   and render cost, peak staging bytes, cache reuse and manual corrections per
   shot. Do not infer studio throughput from a single successful render.

Each stream ships C# API documentation, a runnable headless sample, demonstrated
output, unit and integration coverage. Extend MQ analyzer, layering, NativeAOT,
performance, lifecycle and bare-renderer gates for each production assembly.
Exercise repeated independent hosts, bounded queues, cancellation during readback,
fence retirement, unsupported browser requests and failed publication.

## Alternatives and consequences

* **Beauty-only tracing** remains useful for external footage but cannot recover
  reliable hidden geometry or stable identity from pixels alone.
* **Toon shading alone** is cheaper for previews and background actors. It does
  not express independent drawing timing or a deliberate departure from the rig.
* **Video diffusion as a required stage** would tie reconstruction to model
  availability and inference behavior. It is not required for this workflow.
  An optional assistant may propose edits through the same public authoring APIs.
* **Drawing everything by hand** remains valid. Construction is optional; a
  difficult hero pose may be faster to redraw than to repair procedurally.

The cost is extra capture bandwidth, revision tracking and artistic review.
Stable contours, expressive faces and convincing overlap are not guaranteed by
more passes. Success means the production can choose which decisions to automate,
inspect the result and revise individual drawings without losing approved work.
