# Reference comparison

**Held out: 7.16 → 4.46 dB mean absolute error** across 134 estimated note/chord attacks; 118 improved. All four wiring groups improved on this measure. This is a spectral comparison against a captioned demonstration recording of a comparable guitar, not a listening verdict or an identification of the actual electronics.

## Caption timeline and split

Times are seconds from video start. Lettering was sampled at 4 fps; fades and text movement make the edges approximate. Unlisted gaps are titles, transitions or the outro. BM = bridge + middle in phase; N = neck; BN− and NM− = opposed pairs. The second BM 25% and BM 100% takes were held out in their entirety. Otherwise the last third of each trimmed take was held out. Split times below are rounded; the script uses exact thirds. Intro silence and transition margins were excluded.

| Caption | Wiring / knob | Fit | Held out | Spectral MAE fit, before → after | Held out, before → after |
|---|---|---|---|---|---|
| 3.75–25.5 | BM 25% | 5–25 | — | 5.33 → 4.75 | — |
| 27.75–60.75 | BM 25% | — | 29–60 | — | 7.25 → 3.94 |
| 63–92 | BM 33% | 64–82 | 82–91 | 6.21 → 3.00 | 6.75 → 3.66 |
| 94.25–112.75 | BM 50% | 95–106.33 | 106.33–112 | 11.27 → 5.34 | 10.05 → 4.20 |
| 115–143.25 | BM 75% | 116–133.33 | 133.33–142 | 7.50 → 3.82 | 6.61 → 3.58 |
| 145.25–167.5 | BM 100% | 146–167 | — | 6.27 → 3.02 | — |
| 169.75–185 | N 25% | 171–179.67 | 179.67–184 | 6.83 → 3.58 | 8.76 → 5.72 |
| 187.25–202.5 | N 50% | 188–197.33 | 197.33–202 | 4.98 → 5.02 | 4.94 → 4.07 |
| 204.75–223.5 | N 75% | 206–217.33 | 217.33–223 | 5.06 → 5.62 | 6.04 → 5.88 |
| 225.75–256 | N 100% | 227–245.67 | 245.67–255 | 7.30 → 3.75 | 7.71 → 3.03 |
| 258.25–291.25 | BN− 50% | 259–280.33 | 280.33–291 | 6.69 → 3.85 | 5.93 → 4.22 |
| 294–314 | BN− 100% | 295–307 | 307–313 | 6.90 → 3.50 | 8.83 → 6.39 |
| 316.25–341.75 | NM− 100% | 317–333 | 333–341 | 5.54 → 4.97 | 7.22 → 5.96 |
| 344–381 | BM 100% | — | 345–380 | — | 5.76 → 3.29 |

| Wiring | Fit n | Fit MAE | Held n | Held MAE | Held estimated single notes only |
|---|---:|---|---:|---|---|
| BM | 60 | 7.32 → 3.99 | 59 | 7.24 → 3.73 | 7.81 → 4.24 (18) |
| N | 48 | 6.04 → 4.49 | 39 | 6.89 → 4.60 | 7.09 → 4.79 (19) |
| BN− | 24 | 6.79 → 3.68 | 24 | 7.38 → 5.30 | 9.27 → 6.87 (11) |
| NM− | 12 | 5.54 → 4.97 | 12 | 7.22 → 5.96 | 7.79 → 6.62 (9) |
| All | 144 | 6.66 → 4.19 | 134 | 7.16 → 4.46 | 7.85 → 5.31 (57) |

## Controls and scoring

The reference recording is not included; its 48 kHz stereo decode is read from outside the repository. `compare.py` finds positive spectral-flux peaks, sorts by strength, and keeps at most 12 separated 300 ms windows per split per take. The 40–200 ms body must clear the signal and harmonic-coverage checks: up to four MIDI pitches, estimated jointly by greedy harmonic matching of peaks in 77–5100 Hz, must explain at least 66% of selected peak power. `--detail` prints time, estimated pitches and paired spectra. No captured audio, phrase playback, learned IR or convolution enters the instrument.

Each probe starts a fresh real `Rig` at the estimated notes, octave, wiring and captioned knob, with simultaneous chord assignment, pick 0.8, standard drive 0.58, speaker return 0.12, output 0.65 and no harmony. No inferred velocity, articulations or per-passage gain correction. The original engine had no guitar pot and always ran full. A second comparison forces full on the revised rig. Notes and analysis windows are identical across versions. The body is Hann-windowed, stereo powers averaged and summed into bands with edges 75, 160, 315, 630, 1250, 2500, 5000, 9000 Hz. Each band's fraction of the sum is floored at −30 dB and converted to dB. The score averages absolute paired errors equally across bands and attacks, **not** differences between two whole-file averages.

I inspected captions, level and sparse spectra across the source. Manual parameter comparisons, including a sweep of pluck points, used only fit-window scores. I locked the settings before evaluating paired held-out errors. These are within-recording holdouts, not independent equipment, players or mastering chains. Held-out mean band levels in dB:

| | 75–160 | 160–315 | 315–630 | 630–1250 | 1.25–2.5k | 2.5–5k | 5–9k |
|---|---:|---:|---:|---:|---:|---:|---:|
| Reference | −12.82 | −9.26 | −10.83 | −9.29 | −13.62 | −17.30 | −28.07 |
| Before | −25.02 | −16.33 | −7.13 | −7.17 | −7.22 | −9.28 | −28.44 |
| After | −13.77 | −9.85 | −10.91 | −9.01 | −9.43 | −16.19 | −29.92 |

## Dynamics, distortion and switch contrast

Held-out medians and paired errors, dB. Attack = first 40 ms RMS relative to body. Decay = 210–300 ms relative to body where no further detected attack occurs; only six held-out examples qualify. Overtone ratio = power above 1.5× estimated fundamental through 9 kHz relative to its local peak band, estimated single notes only. It includes string harmonics and other recorded sound, **not** just amp distortion.

| Measure | Reference | Before | After | Paired MAE before → after |
|---|---:|---:|---:|---|
| Body RMS, dBFS | −16.44 | −11.48 | −13.80 | 4.62 → 3.63 |
| Crest | 10.35 | 5.70 | 7.83 | 4.36 → 2.59 |
| Attack | −0.01 | 1.05 | 0.10 | 1.82 → 1.72 |
| Early decay | −0.21 | −1.20 | −0.88 | 1.23 → 1.23 |
| Overtone ratio | 1.79 | 19.41 | 5.96 | 17.23 → 8.93 |

Forcing the new guitar knob to 100% everywhere gives the same held spectral MAE to two decimals (4.46), but worse level/crest errors (4.29/3.43 vs 3.63/2.59). A 400 Hz sine at 0.22 amplitude, drive 0.72, produces a third harmonic of −30.6 dBc at 25% and −14.8 at 100%. The pot changes distortion, not just final loudness. Median stereo correlation across 300 ms held probes was 1.00 → 0.70 vs reference 0.66.

Independent equal-note check, across MIDI 40,43,45,48,50,53,55,57,60,62,64,67,69,72,74,76, all knobs full except default drive and level. Median overtone ratio before → after: BM 20.45 → 6.91, N 13.72 → 1.34, BN− 17.30 → 8.12, NM− 27.08 → 14.52 dB. The opposed neck/middle remains relatively bright and the neck alone most fundamental-heavy. Raising pick from 0.25 to 0.90 (11.1 dB input) gave median body increases 5.79 → 5.36 dB overall: still compressed at full volume. The reference has no known input force from which to infer an actual compression curve.

## Shared parameter changes and reasons

* Pick position 14.5 → 23% of open scale (88 → 140 mm from bridge), consistent with picking around the middle/neck coils in the video. Lower scrape force 0.048 → 0.027 to reduce the identical hard transient's influence on the fundamental. Quadratic modal loss 6.2e−7 → 4.4e−7 per Hz² to retain upper partials later in the body.
* Relative fixed pickup sensitivities 1/1/1 → 0.89/1/1.07, representing height/output balance as string excursion decreases toward the bridge. These affect every use of each coil before signed summation. Distances 147/91/33 mm unchanged. No switch-dependent filter, lookup EQ or preset.
* Pickup/cable Q 1.55 → 1.32 to soften the hot upper mids. Same 2.8 H and 680 pF. New 0–100% pre-booster pot, 3 ms smoothing, tap `v(0.8+0.2v)` and effective 33 kΩ × tap × (1−tap) driving cable capacitance. Mild taper retains clean low-knob detail. Input scaling 0.32 → 0.44 for breakup at full travel, especially on single coils.
* Booster shelf corner 1050 → 850 Hz, low subtraction 0.83 → 0.69 to admit more low-register energy. Cabinet high-pass 99 → 65 Hz. Cone modes 3250 Hz/Q 1.95 and 5650 Hz/Q 0.707 → 3100/Q 1.18 and 5300/Q 1.72 to reduce the broad presence hump without removing all upper bite. Parallel band-pass modes 139 Hz/Q 2.2 × 2.8 and 1040 Hz/Q 2.1 × 0.46 model low-box/room support and midrange projection. Combined scale 0.42 for headroom.
* Idle strings get 6/s extra loss; speaker return is high-passed at 230 Hz and clipped to ±1 before the existing delayed force. These stop the stronger recorded bass from driving unattended strings long after release. The first candidate without this correction had released RMS 0.41 at extreme feedback.
* Separate fixed mic reflections: low-pass update 0.33; left 7.3/17.1/31.1/52 ms at +0.52/−0.43/+0.36/−0.27; right 11.2/23.3/37/59 ms at −0.49/+0.46/+0.34/−0.28. Approximate stereo spread and crest, not measured paths. Overdub room send 0.25 retains panning. Output soft bound `0.94 x / (1+x²)^(1/2)` → `0.94 x / (1+x⁴)^(1/4)` for less squashing below the same ceiling.

## Run the comparison

Requires Python with NumPy, SciPy and SoundFile, for analysis only, and your own copy of a reference whose takes match the table above. "Before" numbers came from an earlier build that is not in this repository. From the sample directory:

```powershell
dotnet build calibration\Probe.csproj -c Release -o artifacts\probe
python calibration\compare.py reference.wav artifacts\probe\Probe.exe --split hold
```
**Limits:** chords, missing fundamentals, bends, room modes and overtones can fool pitch selection, including octave errors. A fresh simultaneous pluck does not recreate string choice, stagger, muting, previous notes or vibrato. Bright neck-only lead passages remain difficult; the 50% and 75% neck fit rows worsened. Held 1.25–2.5 kHz is still ~4.2 dB high, crest is low, early decay has no clear gain and the 5–9 kHz floor hides quiet-band differences. AAC, camera/room, unknown mic chain, backing sound, playing and mastering cannot be disentangled here. Matching these statistics does not prove that the settings are physically unique or that the result sounds right.
