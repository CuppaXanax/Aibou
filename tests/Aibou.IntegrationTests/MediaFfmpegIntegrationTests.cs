using System.Diagnostics;
using Aibou.Plugin.FFmpeg;
using Xunit;

namespace Aibou.IntegrationTests;

public sealed class MediaFfmpegIntegrationTests
{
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
            string sought = Path.Combine(directory, "sought.mkv");
            string pcm = Path.Combine(directory, "decoded.pcm");
            var backend = new FfmpegMediaBackend();
            await RunFfmpegAsync(
                "-f", "lavfi", "-i", "color=c=red:s=32x32:r=10:d=1",
                "-an", "-c:v", "mpeg4", video);
            await RunFfmpegAsync(
                "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000:duration=1",
                "-c:a", "pcm_s16le", audio);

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

            await backend.MuxAsync(video, audio, muxed, videoCodec: "copy", audioCodec: "aac");
            await backend.TranscodeAsync(muxed, sought, new FfmpegTranscodeOptions
            {
                Seek = TimeSpan.FromMilliseconds(250),
                VideoCodec = "mpeg4",
                AudioCodec = "aac"
            });
            await backend.DecodeAudioToPcmAsync(sought, pcm, sampleRate: 48_000, channels: 2);

            Assert.True(new FileInfo(muxed).Length > 0);
            Assert.True(new FileInfo(sought).Length > 0);
            Assert.True(new FileInfo(pcm).Length > 0);
            Assert.Equal(0, new FileInfo(pcm).Length % 4);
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
}
