# Timed media

```powershell
dotnet run -c Release --project samples\Aibou.Samples.Media -- artifacts\theater artifacts\portrait\portrait.mp4
```

The optional second argument opens a local video with FFmpeg/FFprobe, selects
a four-meter `SurfaceLayer` by ray, publishes up to twelve indexed frames to
its `PixelSurface` and saves the last raw linear premultiplied RGBA8 buffer.
This offline probe assumes straight sRGB input after YUV decoding, not HDR.
`MediaPlate.PresentSrgb` can also update an existing linear premultiplied
`GpuDrawingImage` (one full width x height x 4 byte upload per frame).
Alternatively pass the dirty CPU surface to `SurfaceGpuUploader.Sync` in a
Rendering consumer, not both. The caller owns the image, surface and frame.

`Aibou.Media` uses `Aibou.Core.Time.FrameRate` and signed absolute presentation
ticks. Durations are positive; convert absolute start/end boundaries to avoid
drift. Audio block counts represent sample frames, not interleaved scalars.
`MediaBuffer` owns its `IMemoryOwner<byte>` until disposal. `BoundedMediaQueue`
transfers ownership only when `TryWrite` succeeds; failed writes remain the
caller's responsibility. Queues have fixed item and byte limits (64 MiB by
default) and account for each owner's complete memory region, not only its
valid payload length. Writes return false without taking ownership at either
limit. Duplicate queueing throws, disposed buffers are rejected, and payload
access is blocked while the queue owns a buffer. Flush on seeks or generation
changes.

`Aibou.Plugin.FFmpeg` is an opt-in CLI backend. It queries installed muxer,
encoder and decoder capabilities before negotiating output. `DecodeAudioToPcmAsync`,
`EncodePcmAsync`, `TranscodeAsync` and `MuxAsync` invoke real FFmpeg operations;
paths are passed as process arguments (not a shell command). The application
must install FFmpeg separately. Browser runtimes do not provide child processes:
`FfmpegMediaBackend.IsSupported` is false and operations fail explicitly. No
browser codec fallback is implied.

### Desktop deployment and licensing

The managed plugin does not ship FFmpeg binaries or grant codec licenses.
Put `ffmpeg` and `ffprobe` from the same distribution on PATH. Inspect
`ffmpeg -version`, `ffmpeg -L`, `ffmpeg -encoders` and `ffmpeg -decoders`
on the machine that will render. The production example requests PNG input,
PCM16 WAV and MP4 with `libx264` video and `aac` audio; the integration fixtures
also use MPEG-4 Part 2 and FFmpeg's `lavfi` test sources. These are requirements
of those examples, not a promise about every FFmpeg build. The API also accepts
explicit encoder names and supports stream copy for suitable mux operations.

FFmpeg's [license and redistribution terms](https://ffmpeg.org/legal.html)
depend on its build configuration. Enabling GPL components such as libx264
normally makes the resulting FFmpeg build GPL rather than LGPL; nonfree builds
are not redistributable. Check the distribution's license, notices and source
obligations before bundling it. Patent licensing for codecs such as AVC and AAC
is a separate deployment consideration. The CLI boundary does not remove
obligations for binaries you distribute.

### Decoding and encoding

For timed audio, call `OpenAudioAsync` and read with `ReadSampleFramesAsync`
(absolute source sample-frame index) or `ReadAtAsync` (absolute file-relative
time, floored to a sample boundary). Reads return owned interleaved PCM16
`MediaBuffer`s whose PTS and duration count sample frames at the probed sample
rate. Random seeks decode from stream start and trim by sample index for exact
results; a request at EOF throws, and a final partial block reports its actual
sample-frame count. Output blocks are capped at 64 MiB.

For frame-accurate playback, use `OpenVideoAsync` to create an
`FfmpegVideoSource`, inspect `Metadata`, then call `ReadFrameAsync` with a
zero-based decoded-frame index. It returns an owned `MediaBuffer` in tightly
packed RGBA8 with the source PTS/duration and stream clock. FFmpeg decodes from
the beginning for exact index selection, so random access is accurate but not
optimized for interactive scrubbing. `ReadPlaybackFrameAsync` supports a
positive playback rate and optional looping when frame count is known.
`FfmpegVideoColorSpace` and `FfmpegVideoColorRange` can explicitly override
source interpretation; supported matrices are BT.601, BT.709 and BT.2020, and
ranges are limited/TV and full/PC. `Auto` honors the probed metadata. Conversion
produces full-range RGBA; source color information remains available in
`Metadata`.

Encode numbered PNGs with `EncodePngSequenceAsync(pattern, outputPath,
frameRate, startNumber, frameCount, ...)`. It passes the exact rational input
and output frame rate to FFmpeg and optionally maps an audio file. Outputs are
written to a sibling staging file and moved into place only on success;
cancellation/failure removes the partial file and preserves any previous
destination.

The quality overload takes `crf`, `videoBitrate` (bits/s) and `preset` after
`frameCount`. For example, pass `crf: 15, videoBitrate: null, preset: "slow"`
for libx264, or `crf: null, videoBitrate: 12000000, preset: "fast"` for a
target bitrate. CRF (0–51, lower is higher quality) and bitrate are mutually
exclusive. Speed presets (`ultrafast` through `placebo`) and CRF are validated
for libx264 only. A null setting leaves that control to FFmpeg. Existing calls
without quality arguments retain the encoder defaults.

Run the end-to-end sample with:

```powershell
dotnet run --project samples/Aibou.Samples.Media -- .\media-output
```

For movie integration, drive the timeline externally, preserve each stream's
`MediaTimestamp` and `MediaFormat`, feed owned buffers through a bounded queue,
and flush it on seek. At export completion, call `MuxAsync(videoPath, audioPath,
outputPath, videoCodec, audioCodec)`; frame scheduling and GPU readback remain
the movie pipeline's responsibility.
