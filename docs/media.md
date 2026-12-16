# Timed media

`Aibou.Media` uses `Aibou.Core.Time.FrameRate` and signed absolute presentation
ticks. Durations are positive; convert absolute start/end boundaries to avoid
drift. Audio block counts represent sample frames, not interleaved scalars.
`MediaBuffer` owns its `IMemoryOwner<byte>` until disposal. `BoundedMediaQueue`
transfers ownership only when `TryWrite` succeeds; failed writes remain the
caller's responsibility. Queues have fixed item and byte limits (64 MiB by
default) and account for each owner's complete memory region, not only its
valid payload length. Writes return false without taking ownership at either
limit. Flush on seeks or generation changes.

`Aibou.Plugin.FFmpeg` is an opt-in CLI backend. It queries installed muxer,
encoder and decoder capabilities before negotiating output. `DecodeAudioToPcmAsync`,
`EncodePcmAsync`, `TranscodeAsync` and `MuxAsync` invoke real FFmpeg operations;
paths are passed as process arguments (not a shell command). The application
must install FFmpeg separately. Browser runtimes do not provide child processes:
`FfmpegMediaBackend.IsSupported` is false and operations fail explicitly. No
browser codec fallback is implied.

Run the end-to-end sample with:

```powershell
dotnet run --project samples/Aibou.Samples.Media -- .\media-output
```

For movie integration, drive the timeline externally, preserve each stream's
`MediaTimestamp` and `MediaFormat`, feed owned buffers through a bounded queue,
and flush it on seek. At export completion, call `MuxAsync(videoPath, audioPath,
outputPath, videoCodec, audioCodec)`; frame scheduling and GPU readback remain
the movie pipeline's responsibility.
