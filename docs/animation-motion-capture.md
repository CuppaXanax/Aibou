# Motion capture

For offline VRM Animation 1.0, load a binary `.vrma` (or its cooked `.aiboubin`)
with `IContentManager.LoadModelAsync`. Resolve the meshless model's skeleton and
animation clip handles and construct `Aibou.Animation.Humanoid.VrmaPlayer`
with that skeleton, clip and the destination `SkeletonRoleProfile`. Call
`Sample(timeSeconds, targetPose, loop: true)` on a destination bind pose. The
player uses `VrmaRetargeter` for mapped joints and hips scaling. Read
`Expressions` by name and `LookAtRotation` (+Z forward) for the avatar's
facial controls. `SourcePose` also retains joints outside the retargeter's
bone set. The importer accepts dense embedded float LINEAR and STEP tracks;
sparse accessors and CUBICSPLINE are not supported.

For an animated character, build the profile from the target skeleton and
pass the same profile to `AvatarRuntime` and `VrmaPlayer`. Call `Attach` once
and use `GetDeformation(i)` for each model primitive, not one handle for the
entire character. Sample into a separate `SkeletonPose`, set named expressions,
then `Evaluate` before the animation tick. `Seek` resets spring history; replay
fixed steps from a known starting point when the shot needs inertia. Refresh
the scene's mesh, material and deformation handles after `ReplaceAvatar`.
Call `Detach` before shutting down animation.

The profiles map exported skeletons, not native Unreal or Unity project files.
Use explicit role overrides for custom rigs. Re-cook existing model packages
before loading them with the shared avatar schema.

`Aibou.Animation.MotionCapture.Core` is the portable data and transport boundary
and references only `Aibou.Core`; `Aibou.Animation.MotionCapture` prepares
replay against `Aibou.Animation` poses. No capture provider,
rigging assembly, renderer, or editor is required to load and replay a take.

## Capture and timing

Use the take's `FrameRate` as the session tick rate. Convert each device's
absolute tick boundary with its `CaptureClockMapping` before merging streams;
never accumulate rounded durations or infer missing samples from receive time.
Pose frames retain actor, stream, stream-order, and source-ordinal identities.
Equal timestamps sort by stream order and source ordinal. `BoundedMotionCaptureBuffer`
is a fixed-capacity synchronized queue: select `DropOldest` for live tracking or
`RejectNewest` when an offline producer can retry; inspect `DroppedCount` and
record corresponding `CaptureGap` metadata. `Flush` advances its generation for
seek/discontinuity handling.

`OscVmcDecoder.TryDecode` accepts OSC messages and nested OSC bundles containing
VMC `/VMC/Ext/Root/Pos` and `/VMC/Ext/Bone/Pos` messages. The destination span
sets the maximum decoded message count. Invalid or over-capacity packets fail
without publishing a partial count. Decoded samples retain byte offsets into the
input packet for their UTF-8 names, so decode itself is allocation-free and those
names must be consumed before reusing the packet buffer. UDP socket ownership and
provider lifecycle belong to the host. For a direct desktop UDP path,
`UdpMotionCaptureReceiver.RunAsync` binds a caller-selected endpoint, decodes VMC
datagrams, and stores them in fixed-capacity `BoundedMotionCaptureBuffer` slots.
The receive loop reuses its packet and decode arrays, stores copied name bytes in
preallocated queue slots, and uses a reusable `SocketAddress` rather than
allocating an endpoint per datagram. Use `TryReadBorrowed` for zero-allocation
synchronous span consumption; spans cannot be retained beyond the callback.
Live storage has one preallocated spare slot for a borrowed packet in flight;
the slot and name/sample bounds are included in the receiver's 64 MiB storage cap.
For borrowed samples, `VmcPoseSample.NameOffset` is relative to the callback's
`nameBytes` span (use `sample.GetNameBytes(nameBytes)`), not the original datagram.
`TryRead` is the explicit snapshot/recording path and creates immutable frame
objects only when requested. Use the assigned `BoundEndPoint` when binding port zero; inspect malformed,
ignored, rejected, and buffer-dropped counters. Supply a clock mapping and device
clock in the same rate. Without a custom clock, the receiver uses
`Stopwatch.GetTimestamp` and requires a matching `Stopwatch.Frequency` mapping.
`CaptureTimingDiagnostics` reports monotonic timestamp interval jitter and
counts older/duplicate timestamps separately; it uses the configured nominal
capture rate and excludes reordered/duplicate samples from jitter averages.
Legacy root
packets and VMC root
packets with scale/offset vectors are both retained; see the
[VMC protocol](https://protocol.vmc.info/english.html).
VMC `/VMC/Ext/Blend/Val` expressions decode into scalar channels.
The UDP receiver requires desktop socket support: browsers cannot open arbitrary
UDP sockets, so browser capture needs a separate host relay or WebRTC provider.
The loopback fixture exercises the desktop receiver without hardware.

## Takes and replay

`MotionCaptureTakeCodec` reads and writes a little-endian, version-1 `.aiboutake`
stream. The format preserves actors, device clock mappings, calibration,
timestamped pose frames, separately timestamped interleaved audio, markers,
scalar expression channels, and data-loss gaps. Strings are strict UTF-8 and
section capacities are checked before allocation. Streams stay owned by the
caller. The codec intentionally
does not encode a device codec or depend on a vendor SDK.

Frames can also record arbitrary scalar channels for camera and device data;
use stable names such as `camera.position.x`, `camera.fov`, or
`device.headset.battery` and keep multi-value fields as consistently named
components. These channels are part of the version-1 take round trip.

Construct a `MotionCaptureReplay` off the evaluation path to prepare actor-to-
skeleton name bindings. The compatible three-argument constructor preserves
exact names. The overload accepting `MotionCaptureNameMap.HumanoidWithArkit`
maps common VMC, Mixamo, and VRM humanoid aliases to standard humanoid joint
names and prefixes recognized ARKit blend-shape channels with `ARKit.`.
`Evaluate` samples any absolute session tick directly,
interpolating poses and applying the stored actor calibration without firing
events. It clamps outside the captured interval and restores unmatched joints
to the bind pose, so scrubbing is random-access and has no external effects.
Use `CopyCrossedMarkers` for forward-only `(previous, now]` event delivery and
`CopyChannelsAt` for interpolated named channels. `MotionCaptureAudioReplay`
prepares only one actor's tracks and copies audio beginning at an absolute
session tick, converting to sample-frame boundaries with the take's exact
`FrameRate`; separate actor replay instances cannot read each other's dialogue.
The legacy indexed `CopyAudio` remains available for callers that intentionally
manage take-wide tracks. Audio is uncompressed interleaved float data; audio
encoding/mixing and world transform application remain caller responsibilities.

Version 1 is a raw-capture interchange subset: it round-trips the documented
actor, clock, calibration, pose, scalar-channel, marker, gap, and float-audio
fields. It does not encode skeleton assets, baked animation clips, trim edit
decisions, camera images, or vendor-specific device metadata. Trim/bake and
render/export packaging remain host responsibilities.

## Existing rig and physics evidence

The integration audit found `JoltPhysicsWorld3D.CreateSoftBodyCloth` creates a
pinned cloth grid with faces and compliance constraints; this capture work does
not alter the Jolt solver or claim garment attachment/deformation integration.
The rig audit found `ControlRig` evaluates ordered nodes over flat
`RigHierarchy` pose storage. Motion capture remains independent of Rigging;
prepared replay targets `AibouSkeleton` names and does not change rig evaluation.

Run the portable Seed-san-labeled fixture sample with:

```powershell
dotnet run --project samples\Aibou.Samples.MotionCapture
```

An optional first argument selects the output take path. The sample creates a
small deterministic fixture; it does not redistribute or require a VRM asset.

Use `MotionCaptureAudioReplay.GetTrack` to inspect each selected actor track
and `CopyWindow` to place it on a native-rate sample timeline. The window
starts at an absolute sample-frame index relative to session zero, not an
interleaved scalar index. Unrecorded regions are cleared to silence. A caller
can split windows at any frame without accumulating rounding errors. See the
[headless take example](virtual-production.md#editable-two-shot-production-sample)
for mixing and rendering the fixture with a separately authored camera edit.
