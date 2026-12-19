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

TBD (rendering workstream).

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
