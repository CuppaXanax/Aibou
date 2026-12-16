# Motion capture

`Aibou.Animation.MotionCapture.Core` is the portable data and transport boundary;
`Aibou.Animation.MotionCapture` prepares replay against `Aibou.Animation` poses.
They depend only on Core and Animation respectively. No capture provider,
networking stack, rigging assembly, renderer, or editor is required to load and
replay a take.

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
provider lifecycle belong to the host, not this portable assembly. Legacy root
packets and VMC root
packets with scale/offset vectors are both retained; see the
[VMC protocol](https://protocol.vmc.info/english.html).
VMC `/VMC/Ext/Blend/Val` expressions decode into scalar channels.

## Takes and replay

`MotionCaptureTakeCodec` reads and writes a little-endian, version-1 `.aiboutake`
stream. The format preserves actors, device clock mappings, calibration,
timestamped pose frames, separately timestamped interleaved audio, markers,
scalar expression channels, and data-loss gaps. Strings are strict UTF-8 and
section capacities are checked before allocation. Streams stay owned by the
caller. The codec intentionally
does not encode a device codec or depend on a vendor SDK.

Construct a `MotionCaptureReplay` off the evaluation path to prepare actor-to-
skeleton name bindings. `Evaluate` samples any absolute session tick directly,
interpolating poses and applying the stored actor calibration without firing
events. It clamps outside the captured interval and restores unmatched joints
to the bind pose, so scrubbing is random-access and has no external effects.
Use `CopyCrossedMarkers` for forward-only `(previous, now]` event delivery and
`CopyChannelsAt` for interpolated named expressions and `CopyAudio` for bounded
sample-frame reads into caller storage. Replay needs no capture hardware; audio
encoding/mixing and world transform application remain the caller's integration
responsibility.

Run the portable Seed-san-labeled fixture sample with:

```powershell
dotnet run --project samples\Aibou.Samples.MotionCapture
```

An optional first argument selects the output take path. The sample creates a
small deterministic fixture; it does not redistribute or require a VRM asset.
