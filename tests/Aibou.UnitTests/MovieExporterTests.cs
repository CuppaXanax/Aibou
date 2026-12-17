using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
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
    public void SyncExportPreservesOwnerThreadThroughWarmupShutterCutAndResume()
    {
        string output = CreateOutputDirectory();
        try
        {
            int ownerThread = Environment.CurrentManagedThreadId;
            var evaluator = new ThreadRecordingEvaluator(ownerThread);
            MovieExportOptions options = CreateOptions(output) with
            {
                StartFrame = 10,
                WarmupFrames = 2,
                FrameCount = 3,
                Supersampling = 2,
                SpatialSamples = 2,
                ShutterFraction = 0.5,
                ShutterOffset = 0.25,
                CutFrames = [9, 10],
            };
            MovieExportResult first = new MovieExporter(evaluator, CreateMixer()).Export(options);

            Assert.Equal(20, evaluator.Contexts.Count);
            Assert.All(evaluator.ThreadIds, thread => Assert.Equal(ownerThread, thread));
            Assert.Equal("frame_00000010.png", Path.GetFileName(first.FramePaths[0]));
            Assert.True(evaluator.Contexts[0].IsWarmup);
            Assert.True(evaluator.Contexts[0].ResetHistory);
            Assert.True(evaluator.Contexts[4].IsCut);
            Assert.True(evaluator.Contexts[4].ResetHistory);
            Assert.Single(evaluator.Contexts.Skip(4).Take(4), context => context.ResetHistory);
            Assert.True(evaluator.Contexts[8].IsCut);
            Assert.True(evaluator.Contexts[8].ResetHistory);
            Assert.False(evaluator.Contexts[9].ResetHistory);
            Assert.False(evaluator.Contexts[10].ResetHistory);
            Assert.False(evaluator.Contexts[11].ResetHistory);
            Assert.Single(evaluator.Contexts.Skip(8).Take(4), context => context.ResetHistory);
            Assert.Equal(10.375 / 24, evaluator.Contexts[8].TimeSeconds, 8);
            Assert.Equal(10.625 / 24, evaluator.Contexts[10].TimeSeconds, 8);
            Assert.Equal(evaluator.Contexts[8].SpatialOffsetX, evaluator.Contexts[10].SpatialOffsetX);
            Assert.Equal(evaluator.Contexts[8].SpatialOffsetY, evaluator.Contexts[10].SpatialOffsetY);
            Assert.NotEqual(evaluator.Contexts[8].SpatialOffsetY, evaluator.Contexts[9].SpatialOffsetY);
            Assert.Equal(44 + (6000 * 4), new FileInfo(first.AudioPath).Length);

            evaluator.Contexts.Clear();
            evaluator.ThreadIds.Clear();
            MovieExportResult resumed = new MovieExporter(evaluator, CreateMixer()).Export(options with { Resume = true });
            Assert.Equal(0, resumed.RenderedFrames);
            Assert.Equal(3, resumed.ResumedFrames);
            Assert.All(evaluator.ThreadIds, thread => Assert.Equal(ownerThread, thread));
            Assert.Equal(20, evaluator.Contexts.Count);
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    [Fact]
    public async Task NonzeroStartUsesDifferenceOfAbsoluteAudioSampleBoundaries()
    {
        string output = CreateOutputDirectory();
        try
        {
            MovieExportOptions options = CreateOptions(output) with
            {
                StartFrame = 1,
                FrameCount = 3,
                FrameRate = new FrameRate(30000, 1001),
                AudioSampleRate = 48000,
            };
            MovieExportResult result = await new MovieExporter(new RecordingEvaluator(), CreateMixer()).ExportAsync(options);
            long first = options.FrameRate.ConvertFloor(1, new FrameRate(48000));
            long end = options.FrameRate.ConvertFloor(4, new FrameRate(48000));
            Assert.Equal(4805, end - first);
            Assert.Equal(44 + ((end - first) * 4), new FileInfo(result.AudioPath).Length);
            Assert.Equal("frame_00000001.png", Path.GetFileName(result.FramePaths[0]));
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    [Fact]
    public void ManifestFingerprintIsUnambiguousAndIndependentOfCurrentCulture()
    {
        string output = CreateOutputDirectory();
        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            MovieExportOptions firstOptions = CreateOptions(output) with { FrameCount = 1, SequenceFingerprint = "a|b", AudioFingerprint = "c" };
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            _ = new MovieExporter(new RecordingEvaluator(), CreateMixer()).Export(firstOptions);
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-SA");
            MovieExportResult resumed = new MovieExporter(new RecordingEvaluator(), CreateMixer()).Export(firstOptions with { Resume = true });
            Assert.Equal(1, resumed.ResumedFrames);
            MovieExportOptions collision = firstOptions with { SequenceFingerprint = "a", AudioFingerprint = "b|c", Resume = true };
            Assert.Throws<InvalidDataException>(() => new MovieExporter(new RecordingEvaluator(), CreateMixer()).Export(collision));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
            Directory.Delete(output, recursive: true);
        }
    }

    [Fact]
    public async Task NamedCameraAndRenderPassJobsAreDeterministicAndResumeAsOneFrameGroup()
    {
        string output = CreateOutputDirectory();
        try
        {
            MovieOutputJob[] jobs =
            [
                new() { OutputName = "wide-beauty", CameraName = "wide", RenderPassName = "beauty" },
                new() { OutputName = "close-depth", CameraName = "close", RenderPassName = "depth" },
            ];
            MovieExportOptions options = CreateOptions(output) with { FrameCount = 2, OutputJobs = jobs, CutFrames = [1] };
            var evaluator = new MultiOutputEvaluator();
            MovieExportResult first = await new MovieExporter(evaluator, CreateMixer()).ExportAsync(options);

            Assert.Equal(2, first.Outputs.Count);
            Assert.Equal(jobs.Select(job => job.OutputName), first.Outputs.Select(result => result.OutputName));
            Assert.All(first.Outputs, result => Assert.Equal(2, result.FramePaths.Count));
            Assert.All(first.Outputs.SelectMany(result => result.FramePaths), path => Assert.True(File.Exists(path)));
            Assert.Equal("wide", evaluator.Contexts[0].CameraName);
            Assert.Equal("beauty", evaluator.Contexts[0].RenderPassName);
            Assert.True(evaluator.Contexts[0].ResetHistory);
            Assert.Equal("close", evaluator.Contexts[1].CameraName);
            Assert.Equal("depth", evaluator.Contexts[1].RenderPassName);
            Assert.False(evaluator.Contexts[1].ResetHistory);
            Assert.True(evaluator.Contexts[2].ResetHistory);
            Assert.False(evaluator.Contexts[3].ResetHistory);

            evaluator.Contexts.Clear();
            MovieExportResult resumed = await new MovieExporter(evaluator, CreateMixer()).ExportAsync(options with { Resume = true });
            Assert.Equal(2, resumed.ResumedFrames);
            Assert.Equal(0, resumed.RenderedFrames);
            Assert.Equal(4, evaluator.Contexts.Count);
            MovieOutputJob[] reordered = [jobs[1], jobs[0]];
            await Assert.ThrowsAsync<InvalidDataException>(() => new MovieExporter(new MultiOutputEvaluator(), CreateMixer()).ExportAsync(options with { Resume = true, OutputJobs = reordered }));
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    [Fact]
    public async Task LegacyVersion2DefaultOutputManifestResumesAndMigrates()
    {
        string output = CreateOutputDirectory();
        try
        {
            MovieExportOptions options = CreateOptions(output) with { FrameCount = 3 };
            MovieExportResult original = await new MovieExporter(new RecordingEvaluator(), CreateMixer()).ExportAsync(options);
            JsonObject manifest = JsonNode.Parse(File.ReadAllText(original.ManifestPath))!.AsObject();
            manifest["Version"] = 2;
            manifest["PlanHash"] = ComputeLegacyV2PlanHash(options);
            foreach (JsonNode? record in manifest["Frames"]!.AsArray())
            {
                record!.AsObject().Remove("OutputName");
            }

            manifest["Audio"]!.AsObject().Remove("OutputName");
            File.WriteAllText(original.ManifestPath, manifest.ToJsonString());

            var evaluator = new RecordingEvaluator();
            MovieExportResult resumed = await new MovieExporter(evaluator, CreateMixer()).ExportAsync(options with { Resume = true });
            Assert.Equal(0, resumed.RenderedFrames);
            Assert.Equal(3, resumed.ResumedFrames);
            Assert.Equal(3, evaluator.Contexts.Count);

            JsonObject migrated = JsonNode.Parse(File.ReadAllText(original.ManifestPath))!.AsObject();
            Assert.Equal(3, migrated["Version"]!.GetValue<int>());
            Assert.All(migrated["Frames"]!.AsArray(), record => Assert.Equal(string.Empty, record!["OutputName"]!.GetValue<string>()));
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    [Fact]
    public void UnsupportedNamedOutputIsRejectedBeforeCreatingOutputDirectory()
    {
        string output = Path.Combine(AppContext.BaseDirectory, "movie-unsupported-" + Guid.NewGuid().ToString("N"));
        try
        {
            MovieExportOptions options = CreateOptions(output) with
            {
                OutputJobs = [new MovieOutputJob { OutputName = "unknown", CameraName = "missing", RenderPassName = "depth" }],
            };
            var exception = Assert.Throws<NotSupportedException>(() => new MovieExporter(new RecordingEvaluator(), CreateMixer()).Export(options));
            Assert.Contains("camera 'missing'", exception.Message, StringComparison.Ordinal);
            Assert.Contains("render pass 'depth'", exception.Message, StringComparison.Ordinal);
            Assert.False(Directory.Exists(output));
        }
        finally
        {
            if (Directory.Exists(output))
            {
                Directory.Delete(output, recursive: true);
            }
        }
    }

    [Fact]
    public async Task ScaledRenderResolvesLinearPixelsAndAlphaBeforeEncodingAndCannotResumeAtAnotherScale()
    {
        string output = CreateOutputDirectory();
        try
        {
            var options = CreateOptions(output) with { Height = 1, FrameCount = 1, RenderScale = 2, SpatialSamples = 2 };
            var exporter = new MovieExporter(new BlockEvaluator(), CreateMixer());
            var result = await exporter.ExportAsync(options);
            byte[] pixels = DecodePngPixel(File.ReadAllBytes(result.FramePaths[0]));
            Assert.Equal(new byte[] { 0, 188, 188, 188, 255, 255, 0, 0, 128 }, pixels);
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                exporter.ExportAsync(options with { Resume = true, RenderScale = 1 }));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                exporter.ExportAsync(options with { RenderScale = 0 }));
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    private sealed class BlockEvaluator : IMovieSampleEvaluator
    {
        public ValueTask EvaluateAsync(MovieSampleContext context, int width, int height, Memory<float> linearRgba, CancellationToken cancellationToken)
        {
            Assert.Equal((4, 2), (width, height));
            float v = context.SpatialSampleIndex;
            ReadOnlySpan<float> values = [
                0, 0, 0, 1, v, v, v, 1, 1, 0, 0, 1, 0, 1, 0, 0,
                v, v, v, 1, 1, 1, 1, 1, 0, 0, 1, 0, 1, 0, 0, 1
            ];
            values.CopyTo(linearRgba.Span);
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task PngEncodesLinearSamplesAsTaggedSrgb()
    {
        string output = CreateOutputDirectory();
        try
        {
            MovieExportOptions options = CreateOptions(output) with { Width = 1, Height = 1, FrameCount = 1 };
            MovieExportResult result = await new MovieExporter(new ConstantEvaluator(), CreateMixer()).ExportAsync(options);
            byte[] png = File.ReadAllBytes(result.FramePaths[0]);
            byte[] decoded = DecodePngPixel(png);
            Assert.Equal(new byte[] { 0, 188, 137, 255, 255 }, decoded);
            Assert.Contains(Encoding.ASCII.GetBytes("sRGB"), png);
            Assert.Contains(Encoding.ASCII.GetBytes("gAMA"), png);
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

    private static string ComputeLegacyV2PlanHash(MovieExportOptions options)
    {
        using var buffer = new MemoryStream();
        using (var writer = new BinaryWriter(buffer, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true), leaveOpen: true))
        {
            writer.Write(2);
            writer.Write(options.SequenceFingerprint);
            writer.Write(options.AudioFingerprint);
            writer.Write(options.Width);
            writer.Write(options.Height);
            writer.Write(options.FrameRate.Numerator);
            writer.Write(options.FrameRate.Denominator);
            writer.Write(options.StartFrame);
            writer.Write(options.FrameCount);
            writer.Write(options.WarmupFrames);
            writer.Write(options.Supersampling);
            writer.Write(options.SpatialSamples);
            writer.Write(options.ShutterFraction);
            writer.Write(options.ShutterOffset);
            writer.Write(options.AudioSampleRate);
            writer.Write(options.AudioBlockFrames);
            writer.Write((int)options.ImageFormat);
            long[] cuts = options.CutFrames.Order().ToArray();
            writer.Write(cuts.Length);
            foreach (long cut in cuts)
            {
                writer.Write(cut);
            }

            writer.Flush();
        }

        return Convert.ToHexString(SHA256.HashData(buffer.GetBuffer().AsSpan(0, checked((int)buffer.Length))));
    }

    private static byte[] DecodePngPixel(byte[] png)
    {
        using var compressed = new MemoryStream();
        for (int position = 8; position < png.Length;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(position, 4));
            ReadOnlySpan<byte> type = png.AsSpan(position + 4, 4);
            if (type.SequenceEqual("IDAT"u8))
            {
                compressed.Write(png.AsSpan(position + 8, length));
            }

            position += length + 12;
        }

        compressed.Position = 0;
        using var decoder = new ZLibStream(compressed, CompressionMode.Decompress);
        using var pixels = new MemoryStream();
        decoder.CopyTo(pixels);
        return pixels.ToArray();
    }

    private sealed class ThreadRecordingEvaluator(int ownerThread) : IMovieSampleEvaluator
    {
        public List<MovieSampleContext> Contexts { get; } = [];
        public List<int> ThreadIds { get; } = [];

        public async ValueTask EvaluateAsync(MovieSampleContext context, int width, int height, Memory<float> linearRgba, CancellationToken cancellationToken)
        {
            ThreadIds.Add(Environment.CurrentManagedThreadId);
            Assert.Equal(ownerThread, Environment.CurrentManagedThreadId);
            await Task.Delay(1, cancellationToken);
            Assert.Equal(ownerThread, Environment.CurrentManagedThreadId);
            Contexts.Add(context);
            linearRgba.Span.Fill((float)context.TimeSeconds);
        }
    }

    private sealed class ConstantEvaluator : IMovieSampleEvaluator
    {
        public ValueTask EvaluateAsync(MovieSampleContext context, int width, int height, Memory<float> linearRgba, CancellationToken cancellationToken)
        {
            linearRgba.Span.Fill(1);
            linearRgba.Span[0] = 0.5f;
            linearRgba.Span[1] = 0.25f;
            linearRgba.Span[2] = 1;
            return ValueTask.CompletedTask;
        }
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

    private sealed class MultiOutputEvaluator : IMovieSampleEvaluator
    {
        public MovieEvaluatorCapabilities Capabilities { get; } = new(["wide", "close"], ["beauty", "depth"]);
        public List<MovieSampleContext> Contexts { get; } = [];

        public ValueTask EvaluateAsync(MovieSampleContext context, int width, int height, Memory<float> linearRgba, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Contexts.Add(context);
            float value = context.CameraName == "wide" ? 0.25f : 0.75f;
            if (context.RenderPassName == "depth")
            {
                value *= 0.5f;
            }

            linearRgba.Span.Fill(value);
            return ValueTask.CompletedTask;
        }
    }
}
