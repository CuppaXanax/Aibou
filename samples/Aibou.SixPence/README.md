# SixPence

An electric guitar made of maths: six simulated strings, three pickups, a cranked amp and tape echo, with no recordings in it. Play it from a computer keyboard or a MIDI keyboard, or load it in a music program as a VST3 instrument.

| Project | What it is |
|---|---|
| `src/Aibou.SixPence` | The sound engine. Plain C#, with no engine, graphics or Windows dependency. |
| `src/Aibou.SixPence.App` | The playable instrument, drawn by Aibou on D3D12. Publishes as one native program. |
| `src/Aibou.SixPence.Vst` | The same sound engine as a native VST3 plugin: no .NET runtime, no plugin SDK. |

Needs Windows and the .NET 11 SDK. Start with speakers low: the RETURN control can deliberately sustain notes. Run from this directory.

```powershell
dotnet run --project src\Aibou.SixPence.App -c Release
dotnet test test\Aibou.SixPence.Tests -c Release
dotnet publish src\Aibou.SixPence.App -c Release -r win-x64 -p:PublishAot=true -o artifacts\app
```

## VST3 plugin

```powershell
.\package-vst.ps1 -Install
```

This builds `artifacts\SixPence.vst3` for x64 and ARM64 hosts and installs it in `%LOCALAPPDATA%\Programs\Common\VST3`. Native builds need the Visual Studio C++ build tools for both architectures. Rescan plugins, then add **SixPence** to a track as an instrument.

Every control is an automatable parameter, shown with the host's own sliders; the plugin has no window. Settings are saved in the project. Pitch bend covers ±2 semitones, the mod wheel adds vibrato, and "all notes off" works. Output is stereo, 32-bit float, at 32 kHz or higher. It adds no latency of its own.

The plugin runs Aibou-style native C#, but does not use Aibou's renderer. The app is the sample that runs the engine itself as native code.

## App
`--smoke` plays a quiet harmonized A4 and closes after seven seconds, reporting frames, quads and audio diagnostics. `--audio-check` runs the audio thread alone. `--render` needs neither graphics nor an endpoint. It writes three original six-second, 48 kHz PCM16 stereo phrases: Copper Stairs (neck + middle), Edge of Night (reversed middle + bridge), Three Lanterns (A natural minor, alternating minor/major thirds, B diminished resolving to C, then Am). Each runs the interactive engine sample by sample with a short export fade.

### Play

- Chromatic low to high: `Z S X D C V G B H N J M Q 2 W 3 E R 5 T 6 Y 7 U I 9 O`. Home / End change register by an octave, clamped to guitar range E2–E6. Hold notes to sustain. Overlap by 1–2 semitones on a playable string for a hammer or slur; release the newer key for a pull-off. F9 disables automatic slurs for close chords. String choice favours unoccupied low frets; impossible voicings steal a string. Backspace releases notes; Esc exits.
- Left / Right bend the newest note ±2 semitones; Up / Down work the common arm; Space adds vibrato.
- F1–3 enable neck, middle, bridge. F4–6 reverse each. F8 forces MIDI to use the pick slider. Buttons are clickable.
- F7 stacks a diatonic third and fifth on the lead. Tab / Shift+Tab or click + / − to change tonic; Enter or click the mode to switch major / natural minor. Changes apply to held notes. Chromatic lead notes stay untouched: the backing pair follows the scale degree below unless that puts a second against the lead, then uses the degree above. Both voices drop an octave together if the fifth exceeds E6.
- F10 is the long echo: one repeat on the left, a second on the right, the live guitar in the middle. REPEAT (or Delete) sets the gap from 0.3 to 1.2 seconds. Play a phrase, then play a harmony over its repeats. TAPE is the separate short echo.
- Drag any slider. Keyboard equivalents: A/F pick strength, P cycle pick point, **F11/F12 guitar volume**, K/L drive, 0 cycle speaker return, 1 cycle tape send, 4/8 output level. Roll GUITAR down to clean up the amp; LEVEL is after the effects and won't change the drive. Try 25–33% on bridge + middle for cleaner chords, 75–100% for sustain.

### MIDI files

```powershell
dotnet run --project src\Aibou.SixPence.App -c Release -- --song song.mid
dotnet run --project src\Aibou.SixPence.App -c Release -- --song song.mid --track 9 --pickups neck,-middle --guitar-volume 75 --wav song.wav
```

Lists the tracks, then plays one guitar part, chosen by name unless `--track` is given. Starts one second before its first note; later rests are kept. Every control still works while it plays, and you can play along. `--wav` renders instead of opening the window. `--pickups` sets the starting switches; a minus reverses the phase. `--long-echo 0.8` starts with the long echo on at that many seconds. `--guitar-volume` sets the initial guitar knob in live or song mode (0–100, default 100). Bends, mod wheel, tempo changes and bend range are followed. MIDI volume, sustain and other controllers are ignored, as are notes outside E2–E6.

### Practice

```powershell
dotnet run --project src\Aibou.SixPence.App -c Release -- --song song.mid --practice
```

The app opens as a normal guitar. Press **Ctrl+Tab**, or click PRACTICE at the top, to switch to practice and back. It remembers the last song you opened, so later you can start it with no options at all. Leave out `--practice` and the song plays when the app opens, until you switch.

Learn a guitar part from a MIDI file one short phrase at a time, on a loop. Notes fall onto a 27-key keyboard. Gold notes are yours, mint is the one to play next, and the guitar plays the thin grey ones for you.

- It waits for the right key, and wrong keys only get a hint. Click WAITS FOR ME to switch to KEEPS TIME, where the music carries on without you.
- Phrases start at 50% speed with just the main notes. Each good run adds 10%. At full speed you take over more notes and drop back to 50%, until you play all of them. A rough run slows down, never below 25%. Click SLOWER or FASTER to choose for yourself.
- Home / End change phrase; nothing is locked. The last stop is the whole part in one go. Tab changes how many notes are yours, Enter starts again, and LISTEN plays the phrase to you.
- Each part is moved to fit the keys, and the sound is moved back, so you hear the original pitch. Notes that still don't fit, and the lower notes of chords, stay with the guitar. MIDI KEYS covers F3–G5 (the FM-1's default range) and PC KEYS covers the computer keyboard; the app picks one when a MIDI device comes or goes.
- Speeds, note levels and learned phrases are remembered in `%LOCALAPPDATA%\SixPence\practice`.

### FM-1

Connect over USB in MIDI mode. WinMM scans periodically for FM-1/M-VAVE or falls back to the first input. Pass `--midi "name fragment"` to restrict selection. Monitor at bottom left shows device, count, hex status, decimal data bytes. Check the final byte of note-ons (`9x`) with different strikes. If constant, press F8. All channels accepted; bend uses ±2 semitones and CC1 controls vibrato. Out-of-range notes are monitored but ignored. Unplug detection relies on Windows enumeration; Backspace clears stuck notes. No MIDI device required.

### Model and limits

Six 609.6 mm strings, EADGBE, 24 frets. Pinned stiff-string modal solution, up to 48 partials per polarization with split frequencies, increasing high-frequency loss, triangular pluck displacement and short noise contact for the coin. A filtered bridge reaction excites adjacent strings. Signed series voltage comes from spatially integrated string velocity at 147/91/33 mm from the bridge.

All switch positions share the same loaded pickup/cable resonance (effective 2.8 H, 680 pF, Q 1.32), volume divider, treble boost, asymmetric saturation, sag, push-pull saturation and cabinet modes (139 Hz, 1.04, 3.1 and 5.3 kHz). These run at 4× with FIR conversion. Bounded lead cabinet return through a 7 ms path feeds the strings while held. Two additional modal voices each run through a separate amp, speaker, early reflections, fluttering two-head tape and soft limiter, just like the lead. Only then are the tracks mixed, third left and fifth right, with headroom for the stack. See [calibration measurements and limitations](calibration/README.md); no recording or sampled impulse response is used in the toy.

Geometry, loss, circuit values, nonlinear stages and feedback are approximations, not measured hardware or a full amplifier circuit simulation. Slurs retain modal energy rather than simulating finger collisions. Animation slows measured vibration for visibility.

Audio uses a dedicated MMCSS WASAPI shared event thread, not frame audio. Requires a float mix format ≥32 kHz. Restart after changing output devices. Period and buffer are endpoint values; queue is the refill target. Windows can report zero stream latency; neither that nor the queue measures end-to-end delay. Load = callback work time / audio duration. Suspected underruns count empty queues on wake (late wakes on single-period endpoints); not a hardware glitch counter. Keyboard adds up to a frame of polling delay. MIDI events bypass the window thread.
