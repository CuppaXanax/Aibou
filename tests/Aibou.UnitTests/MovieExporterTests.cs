using System.Buffers.Binary;
using Aibou.Audio.Mixing;
using Aibou.Cinematics.Movie;
using Aibou.Core.Time;
using Xunit;

namespace Aibou.UnitTests;

public sealed class MovieExporterTests
{
    [Fact]
    public async Task Export_UsesExactScheduleSupersamplingHistoryAndValidatedResume()
    {
        string output = CreateOutputDirectory();
        try
        {
            var evaluator = new RecordingEvaluator();
            var options = CreateOptions(output) with { Supersampling = 2, CutFrames = [2] };
            var mixer = CreateMixer();
            MovieExportResult first = await new MovieExporter(evaluator, mixer).ExportAsync(options);

            Assert.Equal(4, first.RenderedFrames);
            Assert.Equal(0, first.ResumedFrames);
            Assert.Equal(8, evaluator.Contexts.Count);
            Assert.True(evaluator.Contexts[0].ResetHistory);
            Assert.True(evaluator.Contexts[4].ResetHistory);
            Assert.True(evaluator.Contexts[4].IsCut);
            Assert.False(evaluator.Contexts[5].ResetHistory);
            Assert.Equal(1.0 / 96.0, evaluator.Contexts[0].TimeSeconds, 8);
            Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, File.ReadAllBytes(first.FramePaths[0])[..8]);
            Assert.Equal(44 + (8000 * 4), new FileInfo(first.AudioPath).Length);
            Assert.Equal(32000u, BinaryPrimitives.ReadUInt32LittleEndian(File.ReadAllBytes(first.AudioPath).AsSpan(40, 4)));

            evaluator.Contexts.Clear();
            MovieExportResult resumed = await new MovieExporter(evaluator, CreateMixer()).ExportAsync(options with { Resume = true });
            Assert.Equal(0, resumed.RenderedFrames);
            Assert.Equal(4, resumed.ResumedFrames);
            Assert.Equal(8, evaluator.Contexts.Count);
            Assert.True(evaluator.Contexts[4].ResetHistory);
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    [Fact]
    public async Task ResumeRejectsModifiedFramesAndMismatchedPlans()
    {
        string output = CreateOutputDirectory();
        try
        {
            MovieExportOptions options = CreateOptions(output);
            MovieExportResult result = await new MovieExporter(new RecordingEvaluator(), CreateMixer()).ExportAsync(options);
            byte[] image = File.ReadAllBytes(result.FramePaths[0]);
            await Assert.ThrowsAsync<InvalidDataException>(() => new MovieExporter(new RecordingEvaluator(), CreateMixer()).ExportAsync(options with { Resume = true, SequenceFingerprint = "changed" }));
            image[^1] ^= 0xff;
            File.WriteAllBytes(result.FramePaths[0], image);
            await Assert.ThrowsAsync<InvalidDataException>(() => new MovieExporter(new RecordingEvaluator(), CreateMixer()).ExportAsync(options with { Resume = true }));
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    [Fact]
    public async Task CancellationPreservesManifestAndAllowsResume()
    {
        string output = CreateOutputDirectory();
        try
        {
            using var cancellation = new CancellationTokenSource();
            var evaluator = new CancellingEvaluator(cancellation);
            MovieExportOptions options = CreateOptions(output) with { FrameCount = 2 };
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new MovieExporter(evaluator, CreateMixer()).ExportAsync(options, cancellationToken: cancellation.Token));
            Assert.True(File.Exists(Path.Combine(output, "movie.manifest.json")));
            Assert.False(File.Exists(Path.Combine(output, "frame_00000000.png")));

            MovieExportResult resumed = await new MovieExporter(new RecordingEvaluator(), CreateMixer()).ExportAsync(options with { Resume = true });
            Assert.Equal(2, resumed.RenderedFrames);
            Assert.Equal(0, resumed.ResumedFrames);
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    [Fact]
    public async Task OpenExrFormatWritesExrMagicAndBatchRunsJobsSequentially()
    {
        string root = CreateOutputDirectory();
        string png = Path.Combine(root, "png");
        string exr = Path.Combine(root, "exr");
        try
        {
            MovieExportOptions firstOptions = CreateOptions(png) with { FrameCount = 1 };
            MovieExportOptions secondOptions = CreateOptions(exr) with { FrameCount = 1, ImageFormat = MovieImageFormat.OpenExrHalf };
            IReadOnlyList<MovieExportResult> results = await MovieExporter.ExportBatchAsync(
            [
                new MovieExportJob(firstOptions, new RecordingEvaluator(), CreateMixer()),
                new MovieExportJob(secondOptions, new RecordingEvaluator(), CreateMixer()),
            ]);
            Assert.Equal(2, results.Count);
            Assert.Equal(new byte[] { 0x76, 0x2f, 0x31, 0x01 }, File.ReadAllBytes(results[1].FramePaths[0])[..4]);
            Assert.True(File.Exists(results[0].AudioPath));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string CreateOutputDirectory()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "movie-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static MovieExportOptions CreateOptions(string output) => new()
    {
        OutputDirectory = output,
        SequenceFingerprint = "test-sequence",
        AudioFingerprint = "test-audio",
        Width = 2,
        Height = 2,
        FrameRate = new FrameRate(24),
        FrameCount = 4,
        AudioSampleRate = 48000,
        AudioBlockFrames = 257,
    };

    private static AudioMixer CreateMixer()
    {
        var mixer = new AudioMixer();
        float[] tone = Enumerable.Repeat(0.1f, 16000).ToArray();
        mixer.Play(tone, 2, 48000, AudioMixPlayParams.Default);
        return mixer;
    }

    private sealed class CancellingEvaluator(CancellationTokenSource source) : IMovieSampleEvaluator
    {
        public ValueTask EvaluateAsync(MovieSampleContext context, int width, int height, Memory<float> linearRgba, CancellationToken cancellationToken)
        {
            source.Cancel();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class RecordingEvaluator : IMovieSampleEvaluator
    {
        public List<MovieSampleContext> Contexts { get; } = [];

        public ValueTask EvaluateAsync(MovieSampleContext context, int width, int height, Memory<float> linearRgba, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Contexts.Add(context);
            linearRgba.Span.Fill((float)context.TimeSeconds);
            return ValueTask.CompletedTask;
        }
    }
}
