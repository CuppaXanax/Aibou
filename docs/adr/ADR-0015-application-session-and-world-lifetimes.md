# ADR-0015: Application, game session and world lifetimes

## Status

Proposed. A session is a lifetime boundary to explore in demos, not a new
mandatory host, dependency injection container or project.

## Context

A standalone game often runs once per process. An editor may play a shot,
stop, change a light and play again without restarting. A test may run a
server and client together. Process lifetime is the wrong default for mutable
game state in all three cases.

Today [GameApplication](../../src/core/Aibou.GameApplication/GameApplication.cs)
controls host execution, while [SceneStack](../../src/core/Aibou.Runtime/SceneStack.cs)
queues scene transitions and dispatches updates. Neither a scene change nor
closing a preview should implicitly mean shutting down the editor.

## Proposed decision

### Name the owner before choosing the storage

| Boundary | Responsibility |
| --- | --- |
| Process / platform | Only facilities the platform requires to be process-wide |
| Host (`Aibou.Core`) | Composed services, configuration, diagnostics and owned infrastructure |
| Application (`Aibou.GameApplication`) | Startup, host driving and shutdown policy |
| Session (`Aibou.Runtime`, proposed) | One play, preview, test or capture run; private mutable services, clock, cancellation and scene flow |
| Scene (`Aibou.Runtime`) | Enter, update, overlay policy, exit and scene-owned resources |
| World (`Aibou.World`) | Entity identity, authoritative simulation state and system scheduling |
| Actor / behavior | Local state, bindings and work tied to its logical lifetime |
| Frame | Temporary views and scratch storage; never retain across awaits |

These are ownership boundaries, not a compulsory object tree. An overlay can
borrow the session's world. A level can own a disposable world. Two cameras
can observe one world. A menu may need none. The creator declares which
resources it owns and which it borrows, following
[ADR-0012](ADR-0012-framework-contracts.md).

### Give every entry point the same session contract

Standalone launch, Play in Editor and headless tests supply different services
and drivers but use the same game startup and teardown path:

```text
Create -> Prepare -> Enter initial scene -> Running <-> Paused
                                             |            |
                                             +----+-------+
                                                  v
                                               Stopping -> Disposed
```

Preparation or entry failure also goes through cleanup. A simple application
may use one host per session. Do not require nested hosting or shared devices
until a demo needs them. Validate backend capabilities before starting.

- **Prepare:** bind session-local services and load required content. Publish
  the session only when initialization succeeds. Never expose a global current
  world, player or mutable timeline cursor.
- **Run:** apply scene transitions at documented boundaries. A scene exit
  releases its own resources, not the session's player state or borrowed world.
  Match rules and possession remain optional gameplay policy.
- **Pause:** stop simulation time and discard paused wall time. A manual step
  advances exactly one fixed interval and returns to paused. A presentation
  refresh alone advances none. Application suspension is a separate platform
  constraint; resuming it must not unpause a user-paused take.
- **Stop:** reject new work, cancel outstanding operations, drain callbacks,
  exit entered scenes in reverse order and release owned dependencies after
  their consumers. Unwind partial startup in reverse acquisition order. Stopping
  twice is safe. A late load cannot publish into a subsequent session.

## Consequences and demo evidence

Explicit lifetimes cost setup work but let the same application run many takes.
Run a shot twice in one host, cancel a third during loading, then run it again.
Verify fresh clocks, players and cue cursors; no duplicate handlers; and no
disposal of a borrowed device. Push and pop a pause overlay without destroying
the underlying world. Compare the same scripted inputs in standalone and
headless sessions at matching simulation steps.
