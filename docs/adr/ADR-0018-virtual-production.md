# ADR-0018: Programmable virtual production

Accepted direction; [delivery and evidence](../virtual-production.md) are separate.
Applies to .NET 11 and NativeAOT. ADRs 0001-0005, 0007-0009 and 0012 and
[MQ](../../M1.REFACTOR.PLAN.MD) remain binding. ADRs 0013-0017 are proposals:
preview isolation is required, a new session framework or editor is not.

## Decision

* Use `Aibou.Core.Time.FrameRate(int numerator, int denominator = 1)` for
  frames, samples and device ticks per second. A timestamp is signed `long`
  ticks and its positive reduced rate, relative to an explicit session origin.
  `rate.ConvertFloor(long ticks, FrameRate destination)` rounds toward negative
  infinity with checked wide intermediates. Convert absolute boundaries, never
  sum rounded durations. Frame n owns samples [floor(n*S/F), floor((n+1)*S/F)).
  Subframes use a finer tick rate; convert to float seconds only at curve edges.
  Display labels (including drop frame) do not change elapsed time. Live drivers
  select `SimulationClock.GetDelta(TimeDomain)`; offline callers supply indices.
  Neither installs another fixed-step driver.
* Prepare immutable plans, typed bindings and assets off the frame path.
  Validate cycles, rates, ranges and capacities before publishing. Swap only
  at the owning phase; keep the previous plan on failure. Evaluate half-open
  clips in stable priority then authored order from captured baselines. Scrubs
  sample state without external effects; forward events cross (previous, now].
  Restore a compatible checkpoint or initial state and replay fixed steps
  before subframe sampling. Invalidate checkpoints and history on edits; reset
  view history on cuts and discontinuities. No wall-clock or ambient RNG input.
* Media carries PTS, duration, rate, stream identity and format; audio counts
  sample frames, not interleaved scalars. Map each device origin to session
  time before merging. Versioned takes retain mapping, performer and channel
  IDs, isolated audio, calibration, markers and gaps. Break equal timestamps
  by stable stream order then source ordinal. Never infer missing samples
  from arrival time. Replay requires no capture provider.
* Borrow spans only for the synchronous call. Across queues/awaits transfer
  ownership only on success; release once after last use. Bound each queue;
  offline producers retry or cancel, live overflow reports loss. Flush stale
  generations on seek. GPU upload/readback staging and surfaces survive until
  the last submitted fence completes, including cancellation and replacement.
  Stop producers, drain consumers, retire resources, dispose owned dependencies
  in reverse order. No global preview state; host-supplied instances are borrowed.
* Use generated metadata/codecs or explicit typed C# accessors, not reflection
  or runtime code generation. Expose C# inspection, preview, edit and export
  independently of UI. Authoring, import and offline encoding may allocate;
  warmed evaluation, drawing submission and live buffers must not. Reuse MQ
  diagnostics, recipes and prepared publication. No parallel renderer, service
  locator, scheduler, shader language or editor-only data model.

## Consequences

Exact conversion costs more than float accumulation but remains random-access.
Optional bridges add assembly edges only to consumers that select them. Reject
unsupported codecs, native capture, render passes and browser operations before
starting work; do not synthesize success or substitute a different output.
