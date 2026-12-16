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
runner captures an initial state, keeps bounded periodic checkpoints, restores
the nearest state at or before the requested boundary, then replays one-based
fixed steps.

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
