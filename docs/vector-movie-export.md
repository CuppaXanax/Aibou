# Vector movie export

Reference `src/production/Aibou.Cinematics.Vector.Movie/Aibou.Cinematics.Vector.Movie.csproj`
and call:

```csharp
VectorMovieExportResult result = VectorMovieExport.Render(
    document,
    assetDirectory,
    outputDirectory,
    (canvas, symbolId, localFrame) => drawYourShot(canvas, symbolId, localFrame),
    progress,
    cacheIdentity: "my-draw-content-v1");
```

`draw` is called once per frame with the shot's ID and a zero-based
frame local to that shot. Each callback receives a cleared, transparent,
software-backed `IDrawingCanvas` sized to the document. The document's `Fps`
sets the movie frame rate. The callback should be deterministic and should
draw only from the document and the supplied asset directory.

The output contains `movie.mp4`, `dialogue.wav`, a
`vector-movie-manifest.json`, and `shots/<index>-<id>/frame_<frame>.png`.
Dialogue stems begin at the start of their shot, are decoded to mono PCM16 at
48 kHz, and are trimmed or silence-padded to the shot's exact sample-boundary
duration. Shots without dialogue contribute silence. Shot starts use absolute
frame-to-sample boundaries, avoiding cumulative rounding drift.

The manifest stores SHA-256 fingerprints of each shot's artwork reachable via
`VectorCel.Symbol`, referenced `VectorCel.Image` and shot audio files, plus
hashes of generated PNG/WAV/MP4 files. A shot is reused only when its input
fingerprint and every cached PNG hash match; WAV and MP4 reuse also verifies
their stored hashes. `VectorMovieExportResult` reports rendered/reused counts
and per-shot cache decisions. The optional `IProgress<MovieExportProgress>`
reports rendering, audio-mixing, and completion stages.

FFmpeg must be available on `PATH`. The exporter produces H.264/AAC MP4 using
the FFmpeg backend defaults; codec options, player integration, and command-line
entry points are intentionally outside this API. The optional `cacheIdentity` is part of every visual fingerprint; change it
when callback behavior or external rendering dependencies change. The default
identity preserves the four-argument call shape but cannot detect captured
delegate state changes, so supply a versioned identity for reliable reuse.
