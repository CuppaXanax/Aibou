using System.Text.Json;
using Aibou.Audio.Mixing;
using Aibou.Cinematics.Movie;
using Aibou.Core.Time;
using Xunit;

namespace Aibou.IntegrationTests;

public sealed class MoviePipelineIntegrationTests
{
    [Fact]
    public async Task HeadlessExportProducesContiguousFramesValidatedManifestAndExactAudioDuration()
    {
        string output = Path.Combine(AppContext.BaseDirectory, "movie-integration-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(output);
        try
        {
            var mixer = new AudioMixer();
            float[] tone = Enumerable.Repeat(0.05f, 9600 * 2).ToArray();
            mixer.Play(tone, 2, 48000, AudioMixPlayParams.Default);
            var options = new MovieExportOptions
            {
                OutputDirectory = output,
                SequenceFingerprint = "integration-sequence-v1",
                AudioFingerprint = "integration-audio-v1",
                Width = 8,
                Height = 4,
                FrameRate = new FrameRate(30000, 1001),
                FrameCount = 5,
                Supersampling = 3,
                AudioSampleRate = 48000,
                CutFrames = [3],
            };
            MovieExportResult result = await new MovieExporter(new IntegrationEvaluator(), mixer).ExportAsync(options);

            Assert.Equal(5, result.FramePaths.Count);
            Assert.All(result.FramePaths, path => Assert.True(new FileInfo(path).Length > 50));
            Assert.True(File.Exists(result.ManifestPath));
            long sampleFrames = options.FrameRate.ConvertFloor(options.FrameCount, new FrameRate(options.AudioSampleRate));
            Assert.Equal(44 + (sampleFrames * 4), new FileInfo(result.AudioPath).Length);
            using JsonDocument manifest = JsonDocument.Parse(await File.ReadAllTextAsync(result.ManifestPath));
            Assert.Equal(5, manifest.RootElement.GetProperty("Frames").GetArrayLength());
            Assert.NotNull(manifest.RootElement.GetProperty("Audio").GetProperty("Sha256").GetString());
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    private sealed class IntegrationEvaluator : IMovieSampleEvaluator
    {
        public ValueTask EvaluateAsync(MovieSampleContext context, int width, int height, Memory<float> linearRgba, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Span<float> pixels = linearRgba.Span;
            for (int i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = (float)(context.TimeSeconds % 1);
                pixels[i + 1] = context.IsCut ? 1 : 0.25f;
                pixels[i + 2] = 0.1f;
                pixels[i + 3] = 1;
            }

            return ValueTask.CompletedTask;
        }
    }
}
