# ADR-0025: Playable test failures and network inspection

## Status

Proposed. Extend GameTest rather than building the earlier `Aibou.Testing`
proposal alongside it.

## Context

An assertion says that the server awarded an item and the client never saw
it. A screenshot cannot tell us whether the input was late, the entity was
outside interest or the update was never acknowledged. A successful replay
on a different machine is not proof that the original failure did not occur.

## Decision

**Make a recorded failure inspectable even when it cannot be replayed.**
Drive an ordinary game with simulated input and explicit tick limits. Run
headless for state, rendered for presentation and, where available, with
packaged clients and a dedicated server for transport and deployment.
Keep discovery, parameterized fixtures, assertions and CI reporting common.

Extend the existing [replay artifact](../../src/dev/Aibou.GameTest/GameTestReplayArtifact.cs).
Retain its seed, step, inputs, timeline, failure and entity samples. Add build
and content revisions, actor-independent stable identities, peer, tick,
network conditions, relevant events and selected state. Bound capture and
mark missing intervals. Link images, filmstrips, traces and results to the
same run. Do not require a renderer to open a failed simulation test.

An inspector can select the failure tick, compare peers and explain state
age, priority, interest, bytes, last acknowledgement, baseline eviction and
prediction corrections. Scrub recorded samples without running gameplay.
Only offer re-execution from a compatible starting state with the necessary
inputs, scheduling and external events. Label divergence and preserve the
recording. Test inspection is not a general rollback implementation.

### Assemblies and dependency direction

Names omit `Aibou.`. Arrows point from the consumer to its inputs.

| Consumer → dependencies | Coverage |
|---|---|
| `GameTest` → Core, Platform, Input | Existing scenario runner, virtual input, replay and CI results; no World required |
| `GameTest.World` → GameTest, World, Levels, Networking, World.Networking | Existing world and conditioned multiplayer fixtures |
| `GameTest.Rendering` → GameTest, RHI, Rendering | Existing visual capture and filmstrips |
| `GameTest.Networking` → GameTest, Networking | Proposed split only if non-World fixtures need it; not an existing assembly |
| Network Insights / replay viewer → artifact reader and optional diagnostic streams | Proposed editor and CLI consumers; no editor reference in a server |
| Distributed runner → built applications and GameTest result contracts | Proposed process/device orchestration outside the player |

The proposed `Aibou.Networking.World` bridge exists as **`Aibou.World.Networking`**
→ World, Networking. Keep Networking independent of World. Use
[ADR-0010 (networking)](ADR-0010-iris-inspired-networking.md) for transport,
authority, fixed-step prediction, lockstep, sharding and physics integration.
Treat general snapshot rollback and alternative replicated state stores as
possible amendments there, not a side effect of recording tests. Matchmaking,
accounts and managed hosting are external services, not fixture dependencies.

## Consequences

Recording costs memory and bandwidth. Compare enabled and disabled runs.
Before increasing connection counts, vary tick and snapshot rates independently,
exercise real UDP and in-process clients, burst loss, reorder, reconnects,
interest churn and mass despawns. Report tail freshness, starvation, correction
size, recovery, worker allocations and total memory alongside throughput.
Check authoritative state and cleanup after each soak. Use existing benchmarks
for performance evidence, not assertions based on a planning estimate.

## Open questions

* Which state is safe and small enough to retain in CI? How are traces redacted?
* How do we correlate peer ticks when a client reconnects? Which providers
  can restore a checkpoint rather than offering snapshot inspection only?
