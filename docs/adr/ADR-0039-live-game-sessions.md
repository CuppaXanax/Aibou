# ADR-0039: Live game sessions

## Status

Accepted and implemented for Windows and Linux. `--scene` remains open. Adds a
run mode to [ADR-0029](ADR-0029-test-taxonomy-and-engine-run-modes.md) and
delivers part of the "Reproduce" step in
[ADR-0024](ADR-0024-playground-and-arcade.md).

## Context

A person or coding agent working on a game needs to start it, reach a moment,
look at it, change something and look again. `Aibou.GameTest` can step a game
and capture frames, but only from a compiled test. Nothing could drive a game
that was already running, and failures were text for people to read.

## Decision

**A third run mode.** `--aibou-run session --aibou-session <pipe>` starts the
game paused and windowless. `GameApplication.RunMain()` owns the loop and ticks
only when asked, always by the configured fixed step. The game is the shipping
host with its real services, not a test double.

**A private pipe.** The game listens on a named pipe restricted to the current
user. We rejected loopback TCP because any local user or web page can reach a
port, which would then need its own authentication. Each connection carries one
JSON request line and one response line, so a client needs no state. Requests
carry a protocol version, and a mismatch is an error.

**Commands run between frames on the host thread.** Inspectors and choices
therefore need no locking. The pipe opens before the game starts, so clients
receive startup failures. A crashed game can still be inspected.

**Small hooks in `Aibou.Core`.**

| Contract | Implemented by |
|---|---|
| `ISessionInspector` | `Aibou.World`, and games for their own state |
| `ISessionChoices` | Games. One list and one method. |
| `ISessionInput` | `SimulatedInputState`, registered by the desktop platforms |
| `ISessionFrameCapture` | `Aibou.Rendering` |

`ISessionChoices` is deliberately not a dialogue system. It has no speakers,
conditions or events. Anything richer belongs in an inspector.

**Seeds and recordings.** The host registers `SimulationRandom`, whose sequence
depends only on its seed. A recording stores the seed, the fixed step, inputs
and choice ids. It stores ids rather than numbers so that reordering choices
does not silently change the story.

**Component dumps use reflection.** They need no work from the game. In trimmed
builds, fields may be missing and are reported as such.

## Consequences

- Games get stepping, capture, entity inspection and input without code.
- Choices, and state outside the entity world, need a small class per game.
- Replays are only as deterministic as the game. Wall-clock reads, other
  randomness and background loading can cause drift, and only a missing choice
  reveals it.
- The JSON fields and error codes are a contract between the tool and the
  engine. Breaking changes must raise the protocol version.
- On Linux a crashed game leaves its socket file behind, so the client checks
  for a live session before starting another.

## Open questions

- **`aibou play --scene <name>`.** The engine has no shared way to name, list or
  load a scene: levels, streaming manifests and code-built scenes all differ.
  That needs settling first. Until then, pass a game-specific argument after
  `--`, or replay a recording that reaches the scene.
- Should a replay compare a state hash at intervals to catch drift earlier?
- Should ordinary windowed play be recordable? That needs real input and
  variable frame times in the recording.
- Should `Aibou.GameTest` read session recordings, so a found bug becomes a test?
