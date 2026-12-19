# Lamplighters • engine feedback

## What Players needed

- `Players\Players.cs` (254 lines) owns the `LocalInputUsers` adapter, fixed P1–P4 slots, fixed colors, score-bearing `PlayerState`, connection grace, leave hold, shared-view toggle, and filtered `PlayerCommand` output. `Game\Courtyard.cs` (261 lines) consumes commands and slot IDs; it never sees a device or `LocalInputUser`.
- The chosen player-state mechanism is one stable `PlayerState` object per occupied slot. It carries identity/color/score across destruction and respawn because the `Game` character is a separate slot-indexed pawn. Leaving discards that object, and the next join creates a fresh one. Extraction into `Aibou.Gameplay.Players` should retain the slot/state boundary and make the 1-second leave and 10-second disconnect policies explicit options.
- `LocalInputUsers.Update` emits join/disconnect/reconnect notifications after filtered state updates. The adapter can process them in the same fixed tick. The joined button is consumed by `LocalInputUsers`; the gameplay adapter tracks its own per-device interaction edges, so a held A cannot join repeatedly or retrigger interactions.

## Engine gaps

- `SplitScreenLayouts.ThreeTopWide` gives one full-width top view and two bottom views, while this game needs two top views and one bottom-left view. `Presentation\LayoutAndListeners.cs` (174 lines) applies the built-in layout, then overrides its three normalized viewports; the UI draws the bottom-right join card. No renderer change was needed. A `ThreeTopLeft` layout is a small engine addition: one enum value, one viewport mapping and a focused layout test.
- `IAudioDevice.SetListeners` requires one to four listeners, so a zero-player lobby cannot express “no listeners.” `LayoutAndListeners.BuildListeners` supplies one quiet fallback listener when nobody is joined. The workaround is small; permitting an empty span would require a small API contract and mixer update, plus a no-listener test.
- `GameApplication.RunMain` is not used: `Program.cs` (173 lines) composes `AibouHostBuilder` and owns the Windows pump so it can update the game at a fixed 1/60-second step. It rejects `--aibou-run` with an actionable message; `--aibou-run verify --aibou-frames 120 --aibou-software` was not verified and is unsupported. Bridging the app runner to this manual split-view loop needs a modest composition adapter or a GameApplication-owned frame callback; no engine change was attempted.
- There is no authoring/persistence asset for generated cues. `Presentation\AudioCues.cs` (48 lines) generates mono PCM16 samples in memory and calls `IAudioDevice.LoadPcmSound`, so playback needs no WAV container. A reusable helper could be small for generated one-shots; a pipeline-backed sound asset would be a separate, larger feature. It unloads both generated sound handles before the host disposes its audio device.

## Things that worked well

- `LocalInputUsers` already supplies stable lowest-free slots, keyboard/gamepad ownership, same-platform-slot reconnect, independent filtered state, and held-join suppression.
- `ScreenViewCollection`, `SplitScreenLayouts`, and `ScreenView.Viewport` provide enough public surface for per-player cameras and the three-player vacant quadrant.
- `IAudioDevice.SetListeners` and `LoadPcmSound` cover spatial split/shared listening and in-memory tones without an engine patch.

## Silent mistakes

- Applying `ThreeTopWide` unchanged looks valid and produces three views, but it does not match the requested arrangement. The custom viewport assignment is kept beside `RebuildViews` and the rehearsal checks all three rectangles.
- `LocalInputUser.Index` and player-facing slot numbers are zero-based and one-based respectively. `Players` converts once at join; game and HUD use only the demo's one-based `PlayerState.Slot`.
- `LocalInputUsers.GetGamepad()` remaps the owned controller to index zero. Reading a physical pad index from per-user state would silently miss the controller; only `Players` reads the filtered index-zero state.
- A frame's global `WasKeyPressed` result can remain visible during multiple fixed simulation ticks. `Players` derives keyboard action edges from the filtered down-state and its own previous-state arrays, while the platform join manager retains its own edge detection.
