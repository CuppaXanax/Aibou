# Headless movie export

## Rendering above delivery resolution

`Width` and `Height` are delivery pixels. `RenderScale` is a positive integer
per axis (default 1). For 4K to 1080p, set `Width = 1920`, `Height = 1080`,
`RenderScale = 2` and prepare the evaluator's targets at 3840x2160. The
evaluator receives those larger dimensions. For scale > 1 the exporter sums
each block in linear light with premultiplied alpha, then converts back to
straight RGBA before PNG transfer encoding or HALF EXR output. It retains
one render-size sample and one delivery-size accumulator across all samples
and jobs. Scale changes invalidate resume; native-size manifests remain valid.

`SpatialSamples` repeats the projection at the same time. Before each render
tick, set `scene.Camera.ProjectionJitterPixels = new Vector2(context.SpatialOffsetX,
context.SpatialOffsetY)` in render pixels. The override replaces automatic
temporal jitter. Set it to `null` when returning a borrowed camera to normal
playback. `Supersampling` independently controls temporal sampling across the
shutter. The evaluator must apply the offsets; merely repeating a fixed
projection cannot improve edge coverage.

## Scheduling and files

`Aibou.Cinematics.Movie` provides deterministic, headless scheduling and output independent of a window, render host, or command-line application. A caller supplies an `IMovieSampleEvaluator` for one linear straight-alpha RGBA sample, a borrowed `AudioMixer`, and stable sequence/audio fingerprints. `MovieExporter.ExportAsync` emits numbered PNG or uncompressed four-channel half-float OpenEXR frames, PCM16 stereo WAV, and `movie.manifest.json`. `ExportBatchAsync` runs independent jobs sequentially.

Frames are indexed over the explicit half-open interval `[StartFrame, StartFrame + FrameCount)`. `WarmupFrames` evaluates preceding frames without writing output, so the evaluator can establish deterministic history before the first requested frame; resume replays the same warmup and completed prefix. Each frame averages the Cartesian product of temporal and independent spatial samples. Temporal samples are centered in the shutter interval `frame + ShutterOffset` through `frame + ShutterOffset + ShutterFraction`; spatial offsets are deterministic Halton offsets in pixel units and do not depend on temporal sample index. `FrameRate` defines exact frame/sample boundaries (`floor(frameIndex * sampleRate / frameRate)`); the WAV spans `floor(StartFrame * sampleRate / frameRate)` through `floor((StartFrame + FrameCount) * sampleRate / frameRate)`, not a rounded per-frame duration sum. The evaluator receives exact frame/subframe indices, rational frame rate, sample time in seconds, cut indication, and a reset-history flag. The evaluator is responsible for deterministic scene evaluation and for honoring `ResetHistory` by clearing view/history state. The flag is set only for the first temporal/spatial sample of the first evaluated frame (warmup start when configured), a cut, or a discontinuity; for a multi-output plan it is signaled once on the first output job so the evaluator can reset all view histories together. Cuts are explicit absolute frame indices. Resuming re-evaluates the completed prefix without rewriting it so evaluator history is reconstructed from the configured warmup start; stable callbacks and fingerprints are required.

`MovieExportOptions.OutputJobs` selects the named camera/render-pass combinations to evaluate. Each evaluator advertises its supported names through `IMovieSampleEvaluator.Capabilities`; unsupported requests fail before the output directory or any files are created. The default capability and default job remain `main`/`beauty` for existing single-view evaluators. Jobs are sequential and ordered as supplied. `OutputName` must be unique and either empty (legacy output at the export root) or an ASCII folder name using letters, digits, `-`, and `_`. Each non-empty name receives its own subdirectory of numbered frames; `MovieExportResult.Outputs` reports paths and counts per job, while `FramePaths` remains an alias for the first job. Ordered output names, cameras, and passes are part of the deterministic plan identity. Manifest records are grouped in frame/job order, and resume validates a whole ordered frame prefix across every job.

Set `Resume=true` to continue a matching manifest. The plan fingerprint uses length-prefixed UTF-8 strings and fixed-width binary values (not culture-sensitive text or delimiter joins). It includes sequence/audio fingerprints, dimensions, rational frame rate, start/frame count, warmup, temporal/spatial sample counts, shutter settings, sample rate, block size, image format, cut indices, and ordered output jobs. Every completed output is checked against its SHA-256 before resume; malformed, mismatched, missing, altered, or non-contiguous outputs fail closed. Existing version-2 manifests for the default `main`/`beauty` output are validated with their original plan hash and atomically migrated to version 3. Audio is rendered once and retained only when the manifest's audio fingerprint and output hash validate. The mixer is borrowed and never reset or disposed. For a new render or retry after audio mixing began, recreate/reset the caller-owned mixer to the exact audio state at `StartFrame`; resume skips a validated completed WAV but cannot rewind a partially mixed one. Cancellation preserves atomically-published completed frames and the last manifest.

`CallbackMovieSampleEvaluator` accepts a render callback returning linear, straight-alpha RGBA16F. The [standard renderer capture path](rendering/r1.md#using-the-physical-controls) supplies these pixels on supported native devices. The callback owns shot evaluation, rendering and synchronization. For PNG, an optional `PngDisplayTransform` operates in place on accumulated linear straight-alpha floats **before** the writer converts to sRGB. Set `PngDisplayTransformFingerprint` when supplying this callback; changing it invalidates resume. EXR jobs reject display transforms.

The movie module does not encode or mux a video container, own a renderer, serialize evaluator state or provide a CLI. WAV currently supports RIFF-limited PCM16 stereo; PNG is RGBA8 with linear-to-sRGB transfer encoding and sRGB/gAMA metadata; EXR is uncompressed scanline HALF RGBA and is decoded in validation with the external OpenEXR 3.x reader. No other codecs are silently substituted.

The synchronous `MovieExporter.Export` entrypoint pumps offline I/O continuations on its calling thread, so evaluator calls (including normal captured-context awaits) stay on the original owner thread. `ExportAsync` has ordinary async continuation semantics and makes no thread-affinity guarantee. The synchronous path blocks the caller while offline I/O or evaluator work is pending; evaluator invocations remain on the owner thread, but evaluators must avoid `ConfigureAwait(false)` around thread-affine host calls.

Runnable example: `dotnet run --project samples/Aibou.Samples.Movie/Aibou.Samples.Movie.csproj`; it exports separate `wide-beauty` and `close-depth` camera/pass views. Pass `--resume` to verify the manifest and replay history, or `--exr` to emit EXR frames.
