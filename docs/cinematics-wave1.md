# Cinematics Wave 1

`Aibou.Cinematics.Core` provides exact frame-number timecode on the existing
`Aibou.Core.Time.FrameRate`; labels (including SMPTE drop-frame labels) do not
alter the underlying elapsed frame count.

`Aibou.Cinematics.Animation` provides a C# authoring API for rational-rate
sequences, nested sequences, scalar curves, ordered events and camera shots.
Call `SequenceDefinition.Prepare` away from the frame path to validate ranges,
cycles, curve values and capacity, then create a player with explicit typed
capture/apply accessors. `Seek` is a side-effect-free sample with respect to
events; `AdvanceTo` fires events only across the forward interval
`(previous, current]`. Active clips use half-open ranges, captured property
baselines, stable priority and authoring order. Sampling is random-access and
does not install a clock or fixed-step driver.

`SequenceReplay<TState>` bridges deterministic fixed-step simulation to arbitrary
sequence boundaries. Supply a value-type checkpoint adapter; the runner captures
an initial state, keeps bounded periodic checkpoints, restores the nearest state
at or before the requested boundary, then replays one-based fixed steps. Recreate
the prepared plan and replay runner after edits so stale history cannot be reused.

The prepared camera rigs currently include static, look-at, orbit and linear
dolly shots. They return engine-independent `CameraPose` values; the host owns
camera publication and view-history reset on cuts. Playback, authored data and
camera state are instance-owned; there is no ambient preview state.

The console sample uses a synthetic binding named `Seed-san.x` so it runs
without requiring an untracked VRM file:

```powershell
dotnet run --project samples\Aibou.Samples.Cinematics -c Release
```

Expected output:

```text
Seed-san | 00:00:01:15 | x=-0.250 | camera-x=3.750
```

Wave 1 deliberately does not implement host/rendering adapters, a file-format
codec, engine-specific physics checkpoint state, asset loading, audio, capture
or offline rendering. Integrators can attach binding delegates to their own
components, sample the returned camera pose, and drive playback from supplied
frame indices or an existing `SimulationClock.GetDelta(TimeDomain)` policy.
