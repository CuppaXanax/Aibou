using System.Diagnostics;
using Aibou.Compositing;
using Aibou.Media;
using Aibou.Plugin.FFmpeg;
using Aibou.Surfaces;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Media)]
public sealed class MediaFfmpegIntegrationTests
{
    [Fact]
    public async Task YuvLimitedAndFullRangeAndSupportedMatricesConvertToRgba()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "YuvConversionFixtures", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string raw = Path.Combine(directory, "fixture.yuv");
            string limitedPath = Path.Combine(directory, "limited.mkv");
            string fullPath = Path.Combine(directory, "full.mkv");
            byte[] yuv444p =
            [
                16, 235, 100, 100,
                128, 128, 90, 90,
                128, 128, 200, 200
            ];
            await File.WriteAllBytesAsync(raw, yuv444p);
            await CreateYuvFixtureAsync(raw, limitedPath, "tv");
            await CreateYuvFixtureAsync(raw, fullPath, "pc");

            var backend = new FfmpegMediaBackend();
            FfmpegVideoSource limitedSource = await backend.OpenVideoAsync(limitedPath);
            FfmpegVideoSource fullSource = await backend.OpenVideoAsync(fullPath);
            using MediaBuffer limited = await limitedSource.ReadFrameAsync(
                0,
                FfmpegVideoColorSpace.Bt709,
                FfmpegVideoColorRange.Limited);
            using MediaBuffer limitedInterpretedAsFull = await limitedSource.ReadFrameAsync(
                0,
                FfmpegVideoColorSpace.Bt709,
                FfmpegVideoColorRange.Full);
            using MediaBuffer full = await fullSource.ReadFrameAsync(
                0,
                FfmpegVideoColorSpace.Bt709,
                FfmpegVideoColorRange.Full);
            using MediaBuffer fullInterpretedAsLimited = await fullSource.ReadFrameAsync(
                0,
                FfmpegVideoColorSpace.Bt709,
                FfmpegVideoColorRange.Limited);

            Assert.Equal("tv", limitedSource.Metadata.ColorRange);
            Assert.Equal("pc", fullSource.Metadata.ColorRange);
            Assert.Equal([0, 0, 0, 255], GetRgba(limited, 0));
            Assert.Equal([255, 255, 255, 255], GetRgba(limited, 1));
            Assert.Equal([16, 16, 16, 255], GetRgba(limitedInterpretedAsFull, 0));
            Assert.Equal([235, 235, 235, 255], GetRgba(limitedInterpretedAsFull, 1));
            Assert.Equal([16, 16, 16, 255], GetRgba(full, 0));
            Assert.Equal([235, 235, 235, 255], GetRgba(full, 1));
            Assert.Equal([0, 0, 0, 255], GetRgba(fullInterpretedAsLimited, 0));
            Assert.Equal([255, 255, 255, 255], GetRgba(fullInterpretedAsLimited, 1));

            using MediaBuffer bt601 = await fullSource.ReadFrameAsync(0, FfmpegVideoColorSpace.Bt601, FfmpegVideoColorRange.Full);
            using MediaBuffer bt709 = await fullSource.ReadFrameAsync(0, FfmpegVideoColorSpace.Bt709, FfmpegVideoColorRange.Full);
            using MediaBuffer bt2020 = await fullSource.ReadFrameAsync(0, FfmpegVideoColorSpace.Bt2020, FfmpegVideoColorRange.Full);
            Assert.NotEqual(GetRgba(bt601, 2), GetRgba(bt709, 2));
            Assert.NotEqual(GetRgba(bt709, 2), GetRgba(bt2020, 2));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task AudioSourceReturnsSampleFramePtsAndExactSeekWindow()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "AudioSeekFixtures", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string audio = Path.Combine(directory, "tone.wav");
            await RunFfmpegAsync(
                "-f", "lavfi", "-i", "sine=frequency=997:sample_rate=48000:duration=1",
                "-c:a", "pcm_s16le", audio);

            FfmpegAudioSource source = await new FfmpegMediaBackend().OpenAudioAsync(audio);
            Assert.Equal(48_000, source.Metadata.SampleRate);
            Assert.Equal(1, source.Metadata.Channels);
            Assert.Equal(48_000, source.Metadata.SampleFrames);
            using MediaBuffer prefix = await source.ReadSampleFramesAsync(0, 14_400);
            using MediaBuffer sought = await source.ReadAtAsync(TimeSpan.FromMilliseconds(250), 2_400);

            Assert.Equal(2_400, sought.SampleFrames);
            Assert.Equal(4_800, sought.Length);
            Assert.Equal(12_000, sought.Timestamp.PresentationTicks);
            Assert.Equal(2_400, sought.Timestamp.DurationTicks);
            Assert.Equal(new Aibou.Core.Time.FrameRate(48_000), sought.Timestamp.Rate);
            Assert.Equal(prefix.Data.Slice(12_000 * sizeof(short), sought.Length).ToArray(), sought.Data.ToArray());
            await Assert.ThrowsAsync<EndOfStreamException>(() => source.ReadSampleFramesAsync(48_000, 1));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task FfmpegCapabilitiesDecodeEncodeSeekAndMuxRealMedia()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "MediaFfmpegIntegration", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string video = Path.Combine(directory, "video.mp4");
            string audio = Path.Combine(directory, "audio.wav");
            string muxed = Path.Combine(directory, "muxed.mp4");
            string sequenceMuxed = Path.Combine(directory, "sequence-muxed.mp4");
            string sought = Path.Combine(directory, "sought.mkv");
            string pcm = Path.Combine(directory, "decoded.pcm");
            string sequenceAudioPcm = Path.Combine(directory, "sequence-audio.pcm");
            string pngPattern = Path.Combine(directory, "sequence-%02d.png");
            var backend = new FfmpegMediaBackend();
            await RunFfmpegAsync(
                "-f", "lavfi", "-i", "color=c=red:s=32x32:r=10:d=1",
                "-an", "-c:v", "mpeg4", video);
            await RunFfmpegAsync(
                "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000:duration=1",
                "-c:a", "pcm_s16le", audio);
            await RunFfmpegAsync(
                "-f", "lavfi", "-i", "testsrc=size=32x32:rate=4:duration=1",
                "-start_number", "5", "-frames:v", "4", pngPattern);

            FfmpegCapabilities capabilities = await backend.GetCapabilitiesAsync();
            Assert.Contains("mpeg4", capabilities.Encoders);
            Assert.Contains("pcm_s16le", capabilities.Decoders);
            Assert.True(capabilities.CanDecode(
                new Aibou.Media.MediaFormat(
                    Aibou.Media.MediaStreamKind.Audio,
                    "wav",
                    "pcm_s16le",
                    new Aibou.Core.Time.FrameRate(1),
                    sampleRate: 48_000,
                    channels: 1)));
            await backend.NegotiateOutputAsync(
                new Aibou.Media.MediaFormat(
                    Aibou.Media.MediaStreamKind.Video,
                    "mp4",
                    "mpeg4",
                    new Aibou.Core.Time.FrameRate(1, 1)));

            await backend.EncodePngSequenceAsync(
                pngPattern,
                sequenceMuxed,
                new Aibou.Core.Time.FrameRate(12),
                startNumber: 5,
                frameCount: 4,
                videoCodec: "mpeg4",
                audioPath: audio);
            FfmpegVideoMetadata sequenceMetadata = await backend.ProbeVideoAsync(sequenceMuxed);
            Assert.Equal(new Aibou.Core.Time.FrameRate(12), sequenceMetadata.FrameRate);
            Assert.Equal(4, sequenceMetadata.FrameCount);
            Assert.Equal(32, sequenceMetadata.Width);
            Assert.Equal(32, sequenceMetadata.Height);
            string qualityMovie = Path.Combine(directory, "quality.mp4");
            await backend.EncodePngSequenceAsync(pngPattern, qualityMovie, new(12), 5, 4,
                crf: 15, videoBitrate: null, preset: "slow");
            Assert.Equal(4, (await backend.ProbeVideoAsync(qualityMovie)).FrameCount);
            string settings = System.Text.Encoding.Latin1.GetString(await File.ReadAllBytesAsync(qualityMovie));
            Assert.Contains("crf=15.0", settings);
            await backend.EncodePngSequenceAsync(pngPattern, qualityMovie, new(12), 5, 4,
                crf: null, videoBitrate: 500000, preset: "fast");
            settings = System.Text.Encoding.Latin1.GetString(await File.ReadAllBytesAsync(qualityMovie));
            Assert.Contains("bitrate=500", settings);
            await Assert.ThrowsAsync<ArgumentException>(() => backend.EncodePngSequenceAsync(
                pngPattern, qualityMovie, new(12), 5, 4, crf: 14, videoBitrate: 500000, preset: "slow"));
            await backend.DecodeAudioToPcmAsync(sequenceMuxed, sequenceAudioPcm, 48_000, channels: 2);

            FfmpegVideoSource source = await backend.OpenVideoAsync(sequenceMuxed);
            using MediaBuffer frame2 = await source.ReadFrameAsync(
                2,
                FfmpegVideoColorSpace.Bt709,
                FfmpegVideoColorRange.Limited);
            using MediaBuffer replayedFrame2 = await source.ReadFrameAsync(
                2,
                FfmpegVideoColorSpace.Bt709,
                FfmpegVideoColorRange.Limited);
            using MediaBuffer soughtFrame1 = await source.ReadFrameAsync(1);
            using MediaBuffer loopedFrame2 = (await source.ReadPlaybackFrameAsync(
                3,
                new FfmpegPlaybackOptions(playbackRate: 2, loop: true),
                FfmpegVideoColorSpace.Bt709,
                FfmpegVideoColorRange.Limited))!;
            Assert.Equal(32 * 32 * 4, frame2.Length);
            Assert.Equal("rgba", frame2.Format.PixelFormat);
            Assert.Equal("bt709", frame2.Format.ColorSpace);
            Assert.Equal("full", frame2.Format.ColorRange);
            Assert.True(frame2.Timestamp.DurationTicks > 0);
            Assert.Equal(2L, frame2.SourceOrdinal);
            Assert.Equal(frame2.Data.ToArray(), replayedFrame2.Data.ToArray());
            Assert.Equal(frame2.Data.ToArray(), loopedFrame2.Data.ToArray());
            Assert.NotEqual(frame2.Timestamp.PresentationTicks, soughtFrame1.Timestamp.PresentationTicks);
            Assert.False(frame2.Data.Span.SequenceEqual(soughtFrame1.Data.Span));
            var screen = new PixelSurface(new SurfaceId(1), "theater", 32, 32);
            MediaPlate.PresentSrgb(frame2, screen);
            byte[] first = screen.ReadRgba8Pixels().ToArray();
            MediaPlate.PresentSrgb(soughtFrame1, screen);
            Assert.False(screen.ReadRgba8Pixels().SequenceEqual(first));
            MediaPlate.PresentSrgb(loopedFrame2, screen);
            Assert.True(screen.ReadRgba8Pixels().SequenceEqual(first));
            Assert.True(new FfmpegPlaybackOptions(playbackRate: 2, loop: true)
                .TryMapSourceFrame(3, source.Metadata.FrameCount, out long loopedFrame));
            Assert.Equal(2, loopedFrame);
            Assert.Null(await source.ReadPlaybackFrameAsync(2, new FfmpegPlaybackOptions(playbackRate: 2)));

            await backend.MuxAsync(video, audio, muxed, videoCodec: "copy", audioCodec: "aac");
            await backend.TranscodeAsync(muxed, sought, new FfmpegTranscodeOptions
            {
                Seek = TimeSpan.FromMilliseconds(250),
                VideoCodec = "mpeg4",
                AudioCodec = "aac"
            });
            await backend.DecodeAudioToPcmAsync(sought, pcm, sampleRate: 48_000, channels: 2);

            Assert.True(new FileInfo(muxed).Length > 0);
            Assert.True(new FileInfo(sequenceMuxed).Length > 0);
            Assert.True(new FileInfo(sequenceAudioPcm).Length > 0);
            Assert.True(new FileInfo(sought).Length > 0);
            Assert.True(new FileInfo(pcm).Length > 0);
            Assert.Equal(0, new FileInfo(pcm).Length % 4);

            string cancelOutput = Path.Combine(directory, "cancel-preserves.mp4");
            byte[] previousOutput = [3, 1, 4, 1, 5];
            await File.WriteAllBytesAsync(cancelOutput, previousOutput);
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                backend.EncodePngSequenceAsync(
                    pngPattern,
                    cancelOutput,
                    new Aibou.Core.Time.FrameRate(12),
                    startNumber: 5,
                    frameCount: 4,
                    videoCodec: "mpeg4",
                    cancellationToken: cancelled.Token));
            Assert.Equal(previousOutput, await File.ReadAllBytesAsync(cancelOutput));
            Assert.Empty(Directory.GetFiles(directory, ".cancel-preserves.*.part.mp4"));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private static async Task RunFfmpegAsync(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("ffmpeg")
        {
            UseShellExecute = false,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("-hide_banner");
        startInfo.ArgumentList.Add("-v");
        startInfo.ArgumentList.Add("error");
        startInfo.ArgumentList.Add("-y");
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start FFmpeg integration fixture generation.");
        string diagnostics = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, diagnostics);
    }

    private static async Task CreateYuvFixtureAsync(string rawPath, string outputPath, string range)
    {
        await RunFfmpegAsync(
            "-f", "rawvideo", "-pixel_format", "yuv444p", "-video_size", "4x1", "-framerate", "1",
            "-color_range", range, "-colorspace", "bt709", "-i", rawPath,
            "-frames:v", "1", "-c:v", "ffv1", "-pix_fmt", "yuv444p",
            "-color_range", range, "-colorspace", "bt709", outputPath);
    }

    private static byte[] GetRgba(MediaBuffer buffer, int pixelIndex) =>
        buffer.Data.Slice(pixelIndex * 4, 4).ToArray();
}
