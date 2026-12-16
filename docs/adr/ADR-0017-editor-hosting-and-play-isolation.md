# ADR-0017: Editor hosting and play-in-editor isolation

## Status

Proposed. Validate with a small shot editor and a playable demo before
standardizing editor services or a transport protocol.

## Context

**The editor hosts a game. It does not become the game.** A director may
scrub a camera track while a game is paused, compare two takes, then close
one preview. None of those actions should rewrite the authored scene, advance
an unrelated simulation or require a different gameplay implementation.

[ADR-0011](ADR-0011-wasm-webgpu-and-vscode-editor.md) describes VS Code,
embedded WebGPU views and a native player bridge. This proposal defines the
same lifetime and authoring rules on either side of a process boundary.

## Proposed decision

### Separate the document, the session and the view

| Owner | Owns | Does not own |
| --- | --- | --- |
| Editor document | Authored scene, asset references, timeline, undo history and revisions | Live simulation state |
| Game session | Runtime instances, simulation clock, playback cursors, scoped input and pending work | The source document |
| Viewport | Camera selection, overlays, render target and input focus | The right to advance a shared world |

Create a [session](ADR-0015-application-session-and-world-lifetimes.md)
from an identified document revision. Share immutable assets where supported,
not mutable worlds or playback cursors between independent takes. Multiple
views of one take consume the same evaluated state. Use the standalone game's
composition path with explicit tool services; the player must not depend on
the editor.

Route commands and results by session identity and generation. Apply changes
at [safe boundaries](ADR-0014-execution-phases-and-gameplay-lifecycle.md).
Reject stale input, loads or inspector replies after a restart. Only the
focused view routes gameplay input. Keep gizmos, selection and editor shortcuts
out of game state and clean capture output.

### Keep editing, playing and recording distinct

- **Edit:** change the document through undoable operations. A supported live
  edit may update the preview at a boundary. If rebinding fails, preserve the
  last good preview and report the affected asset. Mark changes requiring a
  restart instead of silently resetting a take.
- **Play:** runtime changes are temporary. Stop discards them by default.
  Applying selected changes back requires an explicit, undoable operation
  against the source revision. Surface conflicts rather than overwriting edits.
- **Record:** capture selected channels into a new take with stable authored
  bindings and timestamps, not transient entity handles. Review before applying.
  Stopping a failed recording must leave the original take intact.

### Distinguish playback, scrubbing and offline capture

| Operation | Time and side effects |
| --- | --- |
| Play | Advance the selected clock and emit eligible cues in playback order |
| Pause / redraw | Reuse the evaluated state; do not advance simulation or replay cues |
| Step simulation | Advance one fixed interval, evaluate and return to paused |
| Seek / scrub | Sample authored tracks at the requested time; suppress gameplay side effects and retire stale [cue waits](ADR-0016-frame-aware-async.md) |
| Capture | Derive sample times from an integer frame index and declared rate, never encoder speed or editor wall time |

At 24 fps output and 60 Hz simulation, one output frame is **not** one physics
step. Advance the simulation to bracket the requested sample and interpolate
where supported. Extra camera views or spatial samples do not advance it again.
If a track depends on simulation history, restore a valid checkpoint and replay
the required inputs, or report that arbitrary seeking is unsupported. Moving a
curve cursor alone cannot reconstruct physics or arbitrary managed state.

Record the content revision, rate, initial state and relevant inputs for a
repeatable take. Do not promise deterministic replay from timestamps alone.

### Respect platform limits

Negotiate device, audio, window and callback ownership before opening a second
preview. If isolation is unavailable, offer a separate player process where
supported or decline the operation clearly. Never silently steal another
session's device or input. Closing a view detaches its resources; stopping a
session cancels its work and releases its owned resources, not the editor's.

## Consequences and demo evidence

Isolation costs memory and makes applying play-state changes deliberate. Prove
the tradeoff with two views of one take and a second independent preview.
Scrub across an audio cue, switch cameras, reload a material, close a view and
restart play. Check for duplicate cues, input leakage, stale callbacks and
unintended document changes. Export the same shot with a deliberately slow
encoder and compare sample times and camera poses, not just frame counts.
