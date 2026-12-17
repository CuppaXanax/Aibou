# Last Call: a cartoon from a C# program

`samples\Aibou.Samples.Cartoon` authors five cuts in a diner. The cat wants
an explanation for the missing emergency doughnut. Pip, a literal-minded
robot, thinks he has one. The program builds the drawings, acting and timing
once; subsequent commands work on the JSON file, not the C# source.

## Reproduce the short

From the repository root, use .NET 11 and FFmpeg on PATH. Only the optional
voice generation step needs Windows PowerShell, System.Speech and the David
and Zira desktop voices. It records each line at 16 kHz, saves the viseme
events, then resamples the audio to 48 kHz without changing cue times.
There is no speech service, microphone or editor in the playback path.
Browser builds support managed document playback, not desktop FFmpeg
export. `VectorMovieExport.Render` throws `PlatformNotSupportedException`
before creating any output on that platform.

```powershell
$project = 'samples\Aibou.Samples.Cartoon'
$dir = 'artifacts\cartoon'
$doc = "$dir\last-call.json"
powershell.exe -NoProfile -File "$project\Record.ps1" $dir
dotnet build $project -c Release
function Toon { dotnet run -c Release --no-build --project $project -- @args }
Toon create $doc
Toon validate $doc
Toon inspect $doc
Toon inspect $doc answer-actor
Toon waveform $doc answer 60
Toon thumbnail $doc answer "$dir\grin.png" 60
Toon sheet $doc answer "$dir\sheet.png" 0 4 10 18 30 34 40 60
Toon onion $doc answer "$dir\onion.png" 5 lead 4 3 0.35
Toon preview $doc "$dir\preview" answer
Toon render $doc "$dir\final"
```

`create` reads the five `*.tsv` and `*.wav` pairs beside the document.
Each TSV starts with a transcript followed by `time-in-100ns-ticks<TAB>viseme`
rows using the System.Speech viseme numbers. If several events land on one
frame the last wins. The mouth returns to rest during pauses. These cues
are editable exposures, not a requirement to regenerate speech. To move
the project, copy the JSON and its referenced WAV and image assets together.
The CLI loads raster cels as straight-alpha sRGB images, keeps them alive
during drawing, and releases them when the command finishes.

`waveform` prints evenly spaced time, minimum, maximum and RMS columns for
the requested bucket count. `sheet` accepts any list of local frame numbers.
`onion` isolates one root layer so that scenery does not cover the ghosts.
Its final three arguments are previous count, next count and opacity.
Supply custom tint colors through `VectorOnionSkinOptions`. `preview` makes
a single-shot movie; use a separate directory from the full export.

## Change one performance

```powershell
Toon inspect $doc answer
Toon retime $doc answer lead motion reaction 48
Toon render $doc "$dir\final"
```

The edit addresses a symbol, layer, track and key by ID. It delays the
reaction from frame 40 to 48 without moving the `settle` pose, changing the
other shots, or retiming the audio. To compare the unmodified and edited
versions automatically, run this **instead** of the manual edit:

```powershell
& "$project\ProveEdit.ps1" $doc "$dir\proof"
```

The proof creates a sibling `last-call.retimed.json`, compares the two
renders, and keeps `original.mp4` alongside the revised `movie.mp4`. It fails
if the movie or all `answer` frames stay identical, the dialogue stem changes,
or any PNG outside that shot changes content or write time. Use a new output directory and remove
the proof's sibling copy before repeating. A shared artwork change can
legitimately invalidate several shots.

`document.ForShot(id)` returns a one-shot view containing just the reachable
symbols. Its lists are separate, but the artwork and shot objects are shared
with the draft. The CLI prepares a player on the first draw of each cache
miss. A cache hit does not prepare a player or resolve images for that shot.
The exporter still checks the source and output hashes and rebuilds the
delivery movie when any shot changes.

## Drawing and timing

`VectorDocument` is an editable draft. Symbols contain back-to-front layers;
each layer has an exposure track and a separate pose track. A key starts at
its zero-based frame and lasts up to the next key. A cel with no drawing,
image or symbol is blank. A one-frame smear is just a drawing followed by
a blank on the next frame. A layer can move on twos while another delivers
mouth shapes on ones. Nested artwork uses shot-local time.

`LastCall.cs` shows how to separate the reusable eye, jaw, body and prop
drawings from per-shot acting. The brows interpolate between compatible
outlines, whereas the mouth switches symbols. The lead stretches into the
opening accent, holds, then follows a cubic motion path into the reaction.
Edit the document rather than rerunning `create`, which replaces the draft.
