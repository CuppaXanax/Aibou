# ADR-0022: Persistent populations across streamed cells

## Status

Proposed. Start with one block, a few businesses and a daily schedule.

## Context

A resident misses work because the player took their vehicle. Unloading the
street should not restore the car, erase the missed shift or pay the resident
twice. Keeping a fully animated, navigating body alive across town is a poor
way to remember an appointment.

## Decision

**Change the cost of simulating a resident without changing who they are.**
Use a persistent identity and one authoritative representation at a time.
Near a player, run decisions, locomotion, animation and physics. Farther away,
follow a simplified route. In an unloaded district, keep the schedule and
significant events. Visibility alone does not decide fidelity: possession,
an active interaction or a second player may keep a resident live.

At a simulation boundary, record the last processed event, time and progress.
Prepare the replacement, validate it against the current revision and transfer
ownership once. If preparation fails, retain the old owner. Catch up missed
events in stable order before materializing the resident. A schedule can
approximate a trip; it cannot reconstruct an unrecorded physics encounter.

### Assemblies and dependency direction

These short names denote proposed `Aibou.Gameplay.*` areas. None has a
project. `→` denotes consumption, not a requirement that every game install
a city simulator.

| Candidate | Responsibility → dependencies |
|---|---|
| `Needs` | Hunger, energy, happiness and stress → elapsed game time and events |
| `Schedules` | Work, school, sleep and appointments → session time and location identifiers |
| `Memory` | Significant encounters → stable identities and dated events |
| `Relationships` | Friendship, rivalry and reputation → participant identities and social events |
| `Economy` | Employment, businesses and transactions → durable accounts and operation identities |
| `AI` | Perception, blackboards, behavior trees, utility, goals and planning → selected state above; optional Navigation and Steering |
| `Population` | Demographics and simulation fidelity → schedules, persistence, spatial interest and optional live AI |

Prefer the later `Gameplay.AI` pitch to a second speculative `Aibou.AI`
assembly. Extract a lower-level planner only if a non-game consumer needs
one. Existing `Aibou.Plugin.DotRecast` → `Aibou.Navigation` → `Aibou.World`
handles pathfinding and avoidance, not motives or memory.

The game adapter → `Aibou.Levels` streaming, [Persistence](ADR-0020-sandbox-tools-and-constructions.md)
and [Possession](ADR-0021-locomotion-and-shared-control.md). The session owns
residents across cell unloads; a cell owns its local representation, not a
second durable copy. This applies [ADR-0015](ADR-0015-application-session-and-world-lifetimes.md)
without requiring a global current world.

## Consequences

Coarse simulation saves work but introduces visible approximations and
storage costs. Compare a continuously observed shift with one interrupted
by unloading, saving, advancing time and returning. Check identity, wages,
relationships and outstanding commitments, not identical foot positions.
Move two cameras across the boundary and verify that one resident remains.

## Open questions

* Which events survive a memory budget, and which must never be discarded?
* What limits catch-up work after a long absence? Which interactions prevent
  demotion, and how are conflicting demands from distant players resolved?
