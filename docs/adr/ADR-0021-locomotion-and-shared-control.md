# ADR-0021: Locomotion, possession and shared control

## Status

Proposed. Try a traversal course and a two-player moving job before extracting
anything from the games.

## Context

Walking, climbing onto a moving truck and driving it are three different
changes. The first changes pose, the second changes how the character moves,
and the third changes what the player controls. A passenger may operate a
crane at the same time. Neither player should acquire the other's input or
need a new identity when the camera splits.

## Decision

**Give control to a role, not the whole vehicle.** Keep player identity across
respawn. Bind actions to the current role and grant only its capabilities.
Transfer control at an [execution boundary](ADR-0014-execution-phases-and-gameplay-lifecycle.md).
Detach old bindings and release [held tools](ADR-0020-sandbox-tools-and-constructions.md)
before accepting new input. On failed entry leave the old role intact.
Replicate the authoritative assignment, not a local camera or managed actor.

Separate the character defaults from composable movement modes. Sample support
motion, surface normal, gravity and intent for the step. Choose one motion
writer or an explicit blend. Test walking, jumping, sprint, crouch and noclip
alongside momentum, ledges, climbing round corners, swimming, gliding and
slope riding. Wall runs, grapples, rails and changing gravity are further
tests, not mandatory states. Use contact targets for hand and foot IK;
animation must not move the same body a second time.

### Assemblies and dependency direction

All short names are proposed `Aibou.Gameplay.*` responsibilities, absent as
projects. `→` names the consumer's inputs. This refines Characters and Players,
not a second controller hierarchy beside [ADR-0013](ADR-0013-gameplay-systems.md).

| Candidate | Responsibility → dependencies |
|---|---|
| `Players` | Identity, join, respawn and player state → session lifetime, input assignments |
| `Possession` | Character, machine and seat transfers → Players, World identities, optional Permissions |
| `Characters` | Ready-to-play controller and grounding → Locomotion, Physics |
| `Locomotion` | Movement modes, transitions and creature gaits → Core math, support queries; optional Animation.Rigging adapter |
| `Steering` | Flocking, pursuit and local avoidance → positions and velocities; optional Navigation |
| `Buoyancy` | Sampled lift and drag → Physics, water height and velocity samples |
| `Vehicles` | Seats, wheels, suspension, propulsion, rail paths and traffic → Physics or spline motion; optional Possession, Steering and Buoyancy |
| `Cameras` | First/third person, free, orbit, spring arms, collision, blends and split views → evaluated poses and view data; optional Physics |
| `Cooperative` | Shared actions and synchronized participation → Players, Interaction; physical carrying uses PhysicsInteraction |
| `Objectives` | Parallel tasks, prerequisites and completion → game events and progress |
| `Activities` | Enter and leave a minigame → role grants, Abilities, Cooperative and Objectives as needed |

Existing `Aibou.Animation.Rigging` → Animation; `Aibou.Plugin.Jolt` → Physics,
World. Neither acquires a dependency on gameplay. `Aibou.Core.Math` and
`.Simd` are existing parts of Core, not new projects. Retain `System.Numerics`
types, scalar fallbacks and measured span-based batch operations; fast math
is not a cross-platform determinism guarantee ([ADR-0012](ADR-0012-framework-contracts.md)).

The proposed `Aibou.Platformer` sample → optional `Aibou.Plugin.LibSM64`
→ native library, collision/input bridge and geometry output. Neither exists.
Keep this research idea outside the managed movement design and distribution.
It has its own solver, fixed cadence, platform and rights questions. An
original movement toy needs neither the plugin nor third-party assets.

## Consequences

Role changes become observable and testable. A shared action also needs a
failure path. Have two players lift a cabinet, split the view, enter a truck
and lose one participant. Verify no stranded grip, repeated input edge,
extra simulation step or stale objective completion. Test the gait logic
separately on four feet and on a swimmer.

## Open questions

* Who arbitrates competing seat requests, and when can a partner take over?
* Which transitions need prediction? What happens to an active objective
  when the second player leaves or a support surface unloads?
