# ADR-0026: Destruction, deformation and water as optional simulation inputs

## Status

Proposed. Prove the boundaries with a tower, a sheet of cloth and a boat,
not a replacement physics engine.

## Context

An object can look soft without deforming its collision shape. A wave can
look convincing while a crate floats a metre above it. A tower can scatter
debris without telling the game which connections broke. In each case the
missing piece is a contract between simulation, rendering and gameplay.

## Decision

**Publish physical state independently of the effect used to display it.**
Run the authoritative work at the [fixed step](ADR-0014-execution-phases-and-gameplay-lifecycle.md).
A headless game can break a bond or sample water without rendering particles,
reading a texture back or loading a camera.

* Begin with pre-fractured bodies and breakable bonds. Emit identified breaks
  once. Try stress-driven clusters before runtime fracture and interior mesh
  generation. Keep health, scoring, repair and ownership in the game.
* Extend the existing Physics cloth work rather than adding a separate soft
  body solver. Test arbitrary attachments, volumetric deformation and local
  crash damage. Publish bounded vertex updates with topology and revision;
  do not let a renderer retain a borrowed solver buffer across steps.
* Give a wave field an origin, units, sample time and parameters. Evaluate
  the same wave model for CPU height, velocity and normal queries and GPU
  displacement. Buoyancy samples points on the hull and applies lift and drag.
  Foam, reflections and lighting do not feed forces back into simulation.

### Assemblies and dependency direction

Names omit `Aibou.`. Arrows point to dependencies.

| Consumer → dependencies | Boundary |
|---|---|
| `Destruction` → Physics, World; optional cooked Content | Proposed bond and cluster processing; no existing project |
| `Physics` → World, Core; `Plugin.Jolt` and `Plugin.Box2D` → Physics, World | Existing contracts and providers, not a promise of matching features |
| Deformation adapter → Physics snapshots, World.Rendering | Proposed bridge for cloth, soft bodies and damaged meshes |
| Water query → Core math; water pass → shared wave parameters, Rendering, Shaders | Proposed independent consumers; no mandatory fluid or graphics package |
| `Gameplay.Props`, `Gameplay.Abilities` → break events; `Gameplay.Buoyancy`, `Gameplay.Vehicles` → water and body queries | Proposed [sandbox](ADR-0020-sandbox-tools-and-constructions.md) and [movement](ADR-0021-locomotion-and-shared-control.md) integrations |
| Presentation adapter → Vfx, Audio, Animation.Rigging as selected | Existing emitters, ribbons, curves, spatial mixing and rigging; integrate debris, collision sounds and reactions above them |

The early missing-subsystem list predates `Aibou.Vfx` → Animation, Shaders,
Rhi and `Aibou.Audio` → Core. Verify GPU particle draw integration, trails,
decals, streaming, DSP, voice budgets and sample-clock synchronization in
actual workloads rather than proposing duplicate projects.

## Consequences

Separate snapshots add storage and synchronization. Compare submerged sample
points to rendered waves at matching times and after an origin shift. Break
a support, replay the impact and remove the debris. Check constraint and
buffer lifetimes with rendering disabled and with two views.

## Open questions

* What break and deformation data must survive a save or replicate to a client?
* Which providers expose the necessary callbacks, attachments and suspension?
  What tolerance is acceptable between CPU and GPU wave samples?
