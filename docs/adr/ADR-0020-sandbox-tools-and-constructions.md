# ADR-0020: Sandbox tools and player-built constructions

## Status

Proposed. This extends the candidate list in [ADR-0013](ADR-0013-gameplay-systems.md),
not the prerequisites for Alpha. The author's decision to wait for playable
demos supersedes both the eight-library list and the shorter five-library plan.

## Context

A player grabs a crate, bolts a wheel to it, wires a switch to a motor and
hands a copy to another player. Spawning another crate is easy. What should
the copy refer to? Who can disconnect the motor? What if the player drops
the tool while the object is held?

The [Playground demo](../../demos/Aibou.Playground/Playground.cs) is a place
to try the interaction. An inventory should still work in a game with no
physics, a construction should work without a menu, and neither should
require an RPG framework.

## Decision

**Separate what a tool does from the change the world accepts.** Equip, aim,
press, update, release, cool down and unequip describe use. A targeting result
is a proposal, not permission. Validate identity, ownership, limits, space
and required capabilities at the authoritative boundary before committing.
Releasing, losing control, deleting the target and disconnecting must all
retire a held constraint exactly once. A canceled preview leaves no bodies.

Capture a construction as a versioned prefab graph, not a dump of the world.
Store local identities, transforms relative to an anchor, asset references,
body properties, constraints and signal connections. Resolve internal links
through a fresh identity map on duplication. Reject unsupported external
links before publishing. Undo a committed edit as one operation against the
expected revision, not by rewinding everyone else's simulation.

### Assemblies and dependency direction

Read `→` as “uses”. Below, short names denote **absent** `Aibou.Gameplay.*`
projects. These are extraction candidates; a dependency can be a small
contract or an optional adapter rather than a project reference.

| Candidate | Responsibility → dependencies |
|---|---|
| `Interaction` | Prompts, triggers, target selection and use → World; optional Physics queries |
| `PhysicsInteraction` | Grab, rotate, freeze, throw or jointly carry → Interaction, Physics |
| `Tools` | Equipped modes and primary/secondary actions → Interaction, input actions |
| `Inventory` | Items, containers, slots and hotbar → item identifiers; equipment adapter → Tools |
| `Abilities` | Attributes, resources, effects, damage and cooldowns → simulation time and typed events |
| `Props` | Configurable, spawnable and breakable objects → Levels prefabs, World; optional Physics |
| `Placement` | Snap and validate a proposed pose → Core math, optional spatial queries |
| `Construction` | Attach, constrain and undo assemblies → Placement, Props, Physics |
| `Logic` | Buttons, timers, sensors, gates and actuators → World signals, simulation time |
| `Permissions` | Ownership, quotas and authorization → player and object identities, not a transport |
| `Persistence` | Saves, checkpoints, progression and duplication → versioned state; graph adapter → Levels, Content and construction data |
| `Dialogue` | Conversations and branching graphs → authored content and state; no UI requirement |
| `Tilemaps` | Grid authoring and play → Content; separate Drawing and Physics integrations |

Existing `Aibou.Levels` → Content, World. `Aibou.Levels.Physics` already joins
Levels and Physics. Keep new capture and restore adapters above those contracts,
not in a solver plugin. Test welds, adjustable springs, motion-type changes,
compound shapes, casts, overlaps, break thresholds and materials against the
public physics API before calling them available.

`Aibou.Frameworks.Sandbox` → selected libraries plus player, spawn, cleanup
and tool rules. `Aibou.Frameworks.RPG` → selected inventory, quest, conversation
and combat conventions. `Aibou.Frameworks.UnrealStyle` → ADR-0013 roles and
optional replication adapters. None exists. The proposed Arena shooter/FPS
and Unity-style conventions are other possible compositions, not dependencies
of those libraries. Prove a second use before extracting any of them.

## Consequences

There is more bookkeeping than serializing entity handles. In return a saved
machine can outlive the session. Duplicate a wired cart twice, undo one copy,
reload the other and verify that only its own wheel turns. Repeat with a
rejected spawn, a broken joint and a disconnected owner. Check body counts.

## Open questions

* Which edits need compensating operations when another player has since acted?
* Can Placement stay inside Construction until a second tool needs it? Which
  state belongs to a reusable prefab and which only to a checkpoint?
