# Cinematics Wave 1

The consolidated `Aibou.Cinematics` assembly provides rational-rate timecode
and deterministic sequence authoring while retaining the public namespaces
`Aibou.Cinematics` and `Aibou.Cinematics.Animation`. It depends on
`Aibou.Animation`, which owns the shared curve and timeline implementation.

Call `SequenceDefinition.Prepare` away from the frame path to validate ranges,
cycles, curves and clip capacity. A player uses explicit typed capture/apply
accessors. `Seek` is a side-effect-free sample with respect to events;
`AdvanceTo` fires events across `(previous, current]`. Active clips use
half-open tick ranges, captured property baselines, and stable priority and
authoring order. Sampling is random-access and does not install a clock or
fixed-step driver.

Float clips, typed `AnimationTimeline` clips, and camera shots support source-range remapping
and deterministic easing. Timeline clips can bind float, Vector2, Vector3,
Vector4 and quaternion tracks with override or additive blending. Track keys
are copied into the prepared plan; later edits to the authoring timeline do not
change existing players. Use `SequenceDefinition.AddEvent` for sequence events.

`SequenceJsonSerializer` writes versioned, indented JSON with source-generated
metadata and stable authoring order, including nested sequences, curves, events
and camera settings. Deserialization validates before returning. A
`SequencePlanStore` parses and prepares a replacement before atomically
publishing it; invalid data leaves the current plan and version unchanged.
Existing players retain their original prepared plan and captured baselines
until those players are released or reset.

Camera rigs include static, look-at, orbit and linear dolly shots. `CameraLens`
preserves sensor dimensions, focal length, aperture, focus distance and lens
shift, with vertical field of view derived from sensor height and focal length.
Camera poses remain engine-independent; the host owns camera publication and
view-history reset on cuts.

`SequenceReplay<TState>` bridges deterministic fixed-step simulation to
arbitrary sequence boundaries. Supply a value-type checkpoint adapter; the
runner captures an initial state, keeps a bounded, step-ordered checkpoint
cache (retaining the initial state), restores the nearest state at or before a
requested boundary, then replays deterministic fixed steps. Reverse seeks use
the same reconstruction path, so their result matches forward evaluation.
When the cache is full it evicts older periodic checkpoints; replay remains
correct but may require more fixed steps.

The owned-session overload accepts an `ISequenceReplayLifetime` to spawn a
preview root before state capture and restore/despawn it on `Dispose`.
`preRollSteps` advances the simulation from negative fixed-step indices through
step zero before capturing the initial replay checkpoint; `Reset` restores the
spawn state and repeats preroll. The lifetime adapter owns only that root.
`TState` and `Restore` must also represent and reconstruct any child instances,
physics state, or other history-dependent data at the exact checkpoint. Replay
steps must be deterministic and safe to invoke again after a seek. The
simulation adapter should not emit irreversible external side effects from
`Step`; dispatch those from host playback separately.

The sample's preview simulation is illustrative state only and is deliberately
separate from the imported VRM and camera renderer. It demonstrates preroll,
reverse-seek reconstruction, deterministic state comparison, and owned-session
cleanup; it does not claim to animate or render the imported model.

The console sample imports a real VRM with `VrmAssetImporter`; it does not
fabricate a character name or model state. Pass a path to an available asset:

```powershell
dotnet run --project samples\Aibou.Samples.Cinematics -c Release -- path\to\avatar.vrm
```

The worktree does not contain `assets\Seed-san.vrm`, so the sample requires an
explicit path here. Output includes the imported asset name and mesh/node
counts, a frame timecode, and the sampled camera position.

The library deliberately does not implement host/rendering adapters,
engine-specific physics checkpoint state, audio, capture or offline rendering.
Integrators can attach binding delegates to their own components, sample the
returned camera pose, and drive playback from supplied frame indices or an
existing `SimulationClock.GetDelta(TimeDomain)` policy.
