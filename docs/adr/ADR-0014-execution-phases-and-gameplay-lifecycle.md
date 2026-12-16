# ADR-0014: Execution phases and gameplay lifecycle

## Status

Proposed. Prove the ordering in playable demos before adding callbacks to the
public surface. Names below describe responsibilities, not a required base class.

## Context

A follow camera needs to see the player's final pose. A character controller
needs to supply motion before physics. A cinematic may take over the camera
without stopping either the player or the editor. None of these relationships
should depend on script registration order.

[ADR-0013](ADR-0013-gameplay-systems.md) separates authoring from execution.
The host owns the frame, the world schedules simulation, and gameplay exposes
the useful points in that schedule. There is no second gameplay loop.

## Proposed decision

### Make the schedule observable

Use host phases and middleware for frame-wide work, not per-actor dispatch.
Resolve dependencies at composition time. Reject cycles and missing required
phases with the dependency path. Expose the resolved order to diagnostics.
Unrelated work has no promised relative order.

The current [EntityWorld](../../src/world/Aibou.World/EntityWorld.cs) order
is the starting contract for a world-driven frame:

| Boundary | Work, in order |
| --- | --- |
| Begin | Commit queued commands, deliver signals, run `PrePhysics`, call `Actor.OnTick` |
| Fixed step, zero or more times | Call `Actor.OnFixedTick`, then run `FixedPhysics` |
| Finish | Run `PostPhysics`, propagate transforms, run `RenderSync`, flush deferred despawns |

Exactly one driver consumes a simulation clock's fixed steps. Scenes, behaviors
and systems sharing that clock participate in those steps rather than draining
it independently. A variable update is not a fixed step. Preserve an input
edge until consumed; do not replay it for every catch-up step.

For a proposed late gameplay hook, finish simulation and pose writes **before**
transform propagation. A camera that reads final world matrices belongs
**after** propagation and before view submission. It writes view data, not a
transform whose propagation has already passed. Rendering another view must
not tick gameplay again. Render synchronization is not GPU completion.

### Keep object lifetime separate from frame order

`Actor` already exposes `OnSpawn`, `OnTick`, `OnFixedTick`, `OnSignal` and
`OnDestroy`. If demos need richer behavior callbacks, use these semantics:

- **Spawn:** bind the entity and required dependencies before user code runs.
  Spawn once per logical lifetime, not once per enable or material reload.
- **Enable / disable:** pair activation with deactivation. Only active behaviors
  receive updates. Re-enabling restores bindings without duplicating them.
- **Start:** if needed, run once before the first eligible update, even if
  that update is a fixed step. Never require an update just to allow cleanup.
- **Despawn:** stop dispatch to a retiring object, cancel owned work, detach
  subscriptions and destroy once at the safe boundary. A replacement entity
  must not inherit pending work from a recycled slot.

Document when mutations requested inside a callback take effect. Queue changes
that would invalidate an active traversal. Bind only implemented hooks. Physics
contacts, editor gizmos, rendering passes and application suspension belong to
their respective integrations, not a universal behavior class.

### Make cinematic control explicit

A shot declares which tracks drive simulation inputs and which drive
presentation. Apply inputs before the affected step and evaluate presentation
at the requested sample time. Give each output one writer or an explicit blend.
On a cut, interruption or exit, release camera control to the previous live
owner. Never settle competing camera writes by whichever callback ran last.

## Consequences and demo evidence

Phase boundaries limit where code can mutate state. In exchange, a frame trace
can explain which pose a camera saw. Record a moving character and a camera cut
with zero, one and multiple fixed steps per frame. Verify one jump per press,
no one-frame camera lag, and identical simulation counts with two viewports.
Trace disable, re-enable and despawn during a callback as well as normal exit.
