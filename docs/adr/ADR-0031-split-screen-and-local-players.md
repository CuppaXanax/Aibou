# ADR-0031: Split-screen and local players

## Status

Proposed. Sections 1 to 3 are being implemented; sections 4 and 5 follow once
those land. Builds on [ADR-0013 (gameplay systems)](ADR-0013-gameplay-systems.md)
and [ADR-0027 (view profiles)](ADR-0027-streamed-worlds-and-view-profiles.md).

## Context

Split-screen for two to four players on one machine is a core requirement,
and games must be able to mix it with online play: two players on one PC
against two on another. The engine already renders several stencil views in
one camera's frame (`RenderScene.Views`, used for portals), polls four
gamepads on every platform and spatializes sound for one listener. It has no
notion of a local player, of a camera per screen region, or of a listener per
player.

The rule from the `--smoke` work applies: anything every co-op game would
copy belongs in the engine, so the template stays thin.

## Decision

### 1. Screen views

The renderer exposes an ordered `ScreenViews` collection of up to four
`ScreenView` values. Each view owns a copied `CameraState`, a normalized
top-left-origin `System.Drawing.RectangleF` viewport, an object culling mask,
and an enabled flag. The renderer floors each viewport edge in output pixels;
overlap is permitted and later views composite over earlier ones. The built-in
layouts are `Single`, `TwoHorizontal`, `TwoVertical`, `ThreeTopWide`, and
`Four`. Picking uses the topmost enabled view and can convert a back-buffer
pixel to that view's normalized coordinates.

An active frame uploads shared scene data once, executes shared passes once,
then executes the per-view pass pipeline and temporal history in each view's
own render-graph scope. Each view renders into its own output-sized texture;
the renderer copies those targets into their floored back-buffer rectangles,
then executes the UI overlay once against the real back buffer. Scene camera
state is restored after rendering. A portal/stencil view may be used with one
screen view; portals combined with multiple screen views fail with an
actionable exception.

Pass scopes:

| Scope | Passes |
|---|---|
| BeforeViews | `SkinCachePass`, `SkyIblBakePass`, `LocalShadowPass`, `ReflectiveShadowMapPass`, `ProbeGiUpdatePass` |
| PerView | `BackBufferClearPass`, `ScreenViewTargetClearPass`, `ShadowMapPass`, `ClusterLightCullPass`, `HairShadowPass`, `DepthPrePass`, `MainGeometryPass`, `OutlinePass`, `AmbientOcclusionPass`, `AoBlurPass`, `IndirectCompositePass`, `RayTracedShadowsPass`, `RayTracedReflectionsPass`, `EdgeOutlinePass`, `TransparentForwardPass`, `SsrPass`, `TaaPass`, `DepthOfFieldPass`, `MotionBlurPass`, `BloomPass`, `RetroPostPass`, `RetroFeedbackHistoryPass`, `CustomPostProcessPass`, `PostProcessPass`, `FxaaPass`, `IntegerUpscalePass`, `CopyTexturePass`, `SpriteBatchPass`, and application passes using the default scope |
| AfterViews | `ScreenViewOutputClearPass`, `ScreenViewCompositePass`, `UiOverlayPass` |

`SkinCachePass` only consumes the already-prepared deformation and mesh data.
`SkyIblBakePass` reads sky/IBL parameters, not camera projection; the first
view supplies the shared lighting buffer. `LocalShadowPass` fits each atlas
tile to its light, not to the camera. `ReflectiveShadowMapPass` uses the
light-direction view and GI-volume projection, not the screen camera;
`ProbeGiUpdatePass` consumes that shared RSM and GI grid. Both execute once
before views, so frame-indexed GI hysteresis and parity advance once per frame.
Other camera-dependent built-in passes remain per-view. The active-view clear
passes clear each view target and the real back buffer before compositing, so
uncovered output pixels retain the configured clear color. The zero-view path
still executes `BackBufferClearPass` against the real back buffer as before.

The zero-screen-view path continues to execute the original pass sequence with
the original graph resource names and back buffer. With N enabled views, the
camera-dependent pass cost is approximately N times the single-view cost.
Each view adds an output target and independent transient/history textures;
history is recreated only when that view's dimensions change. Per-view
resolution scale and post-process settings are deferred. Portals in
split-screen are deferred.

### 2. Input users

`Aibou.Input.LocalInputUsers` manages up to four local users. Each joined user
has a stable slot index, one assigned device, an independent `InputManager`,
and an `IInputState` view filtered to that device. Games explicitly call
`Update(source, deltaTimeSeconds)`; host registration does not pump input.

- A user may be assigned the shared keyboard/mouse or one of four platform
  gamepad slots. A keyboard/mouse user sees keyboard and mouse only. A gamepad
  user sees its gamepad remapped to controller index 0, with all other devices
  hidden. This keeps default gamepad bindings identical for each user.
- Users join explicitly through `Join` or, with `PressToJoin`, when an
  unassigned connected gamepad presses Start/A or the keyboard presses
  Enter/Space. `IsJoinOpen` gates automatic joining; `KeyboardCanJoin` can
  disable keyboard joining. The joining press is consumed for that user's
  first frame. Games choose when a user leaves through `Leave`.
- `MaxUsers` is from one to four. Slots are stable: leaving frees a slot but
  does not move other users. `AssignDevice` can move a joined user to an
  unclaimed device.
- A disconnected gamepad remains assigned to its user's slot. Its input reads
  released until the same platform slot reconnects. Disconnect, reconnect, and
  join notifications are raised after all user states are updated, in that
  order. The platform slot number is the device identity in v1, so a different
  physical pad occupying the same slot counts as the same device.
- Each user's action maps, contexts, and rebinding state are independent.
  `ConfigureActions` runs once for each created user manager. Stick deadzones
  remain controlled by each action's `InputBinding`.

Deferred for input users: split keyboard, stable physical-gamepad identity
across platform slot changes, and persistence of per-user rebinding profiles.

### 3. Listeners

`IAudioDevice` accepts one to four `AudioListener` values. Each spatial voice
uses the nearest listener in world space; equal distances select the lowest
listener index. The managed audio layer transforms the source into that
listener's local space, and each backend spatializes from an identity listener
at the origin. Non-spatial voices are unchanged. `SetListener(position,
rotation)` is equivalent to setting a one-element listener set.

A voice keeps its selected listener until another listener is closer by more
than 0.5 meters. This fixed hysteresis prevents pan flicker near an equal-distance
boundary. Listener changes and voice-position updates re-evaluate selection
without allocating.

Per-player output devices/headphone routing and listener-specific mixes are
deferred; v1 mixes all local players into the shared output.

### 4. Players and sessions

TBD (follows sections 1 to 3). A player slot is identified by a network
connection plus a local index, so couch, online and mixed sessions share one
gameplay code path. Gameplay code sees player slots, never devices or
connections.

### 5. Co-op template

TBD (follows section 4).

## Deferred

TBD.

## Consequences

TBD.
