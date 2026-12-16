# ADR-0016: Frame-aware asynchronous programming

## Status

Proposed. The API sketches are not shipping APIs. Start with a playable
interaction and a cinematic cue before choosing public awaitable types.

## Context

"After two seconds" is ambiguous. A gameplay delay should pause with the
game, an editor timeout should not, and a cue at two seconds into a shot
may be crossed several times or skipped by a seek. `Task.Delay` alone
cannot express those differences.

## Proposed decision

### Name the clock and the resumption boundary

Put the scheduling primitive below gameplay. Bind it to the owning
[session](ADR-0015-application-session-and-world-lifetimes.md) and its
[execution phases](ADR-0014-execution-phases-and-gameplay-lifecycle.md).
Offer convenient gameplay methods without installing a process-wide
synchronization context or creating another frame loop.

```csharp
await Frames.NextAsync(token);
await Frames.NextFixedUpdateAsync(token);
await Frames.EndOfFrameAsync(token);

await Time.Game.DelayAsync(TimeSpan.FromSeconds(2), token);
await Time.Real.DelayAsync(TimeSpan.FromSeconds(2), token);
```

| Wait | Proposed completion contract |
| --- | --- |
| Next frame | Next eligible variable update, never a second dispatch in the current update |
| Next fixed update | Beginning of the next simulation step, possibly in the same rendered frame |
| End of frame | Next CPU frame-end boundary, including this frame if still ahead; not a GPU fence or presentation guarantee |
| Game delay | Scaled simulation time reaches the deadline; pause freezes it and explicit stepping advances it |
| Real delay | Monotonic elapsed time reaches the deadline; dispatch still requires the owner to pump its queue |
| Timeline cue | The specified playback instance crosses the cue under its playback policy, not when a wall timer expires |

An elapsed deadline makes work eligible. It does not authorize a timer thread
to mutate the world. Drain only the work ready at the start of a boundary;
reentrant registrations wait for the next occurrence. A paused editor can pump
tool work without draining gameplay updates. A headless host can finish a CPU
frame without a renderer.

### Make ownership survive suspension

```csharp
private async ValueTask RevealAsync(CancellationToken lifetime)
{
    await playback.WaitForCueAsync("Reveal", lifetime);
    await Frames.NextFixedUpdateAsync(lifetime);
    Spawn<Loot>(Position);
}
```

The example assumes a live playback instance and an owner-scoped token.
Bind waits to the shortest relevant lifetime: interaction, actor, scene,
playback or session. Cancelling a take must detach its cue listeners. Resolve
completion versus cancellation exactly once, including during shutdown when
another frame may never arrive. Observe failures through the owning operation;
do not silently discard a task or block the frame thread on it.

Ordinary .NET I/O remains ordinary .NET I/O. Re-enter the declared owner phase
and check that the target is still live before publishing results. Do not carry
frame-scoped views across an await. Keep high-volume numeric work in systems;
measure scheduling, allocation and cancellation costs before optimizing them.

### A seek is not elapsed time

[TimelinePlayer](../../src/animation/Aibou.Animation/Curves/TimelinePlayer.cs)
already distinguishes `Advance`, which can deliver crossed cues, from `Seek`,
which does not fire intermediate cues. Preserve that distinction. Scrubbing
past `Reveal` must not spawn loot. Bind cue waits to a playback generation;
a discontinuous seek or replacement retires old waits rather than letting a
later take satisfy them. Define loop and reverse eligibility for each cue.

Use sampled tracks for state that must be reconstructible at any time.
An async method's suspended call stack is not a rewindable cinematic timeline.

## Consequences and demo evidence

Explicit clocks add a choice at the call site but remove dependence on machine
speed. Drive a demo with a controllable clock, not sleeps. Exercise two fixed
steps in one frame, pause and single-step, seek across a cue, cancel at the
completion boundary and close the session without another tick. Verify each
wait terminates once and no retired actor or take receives a callback.
