using Aibou.Animation.Vector;
using Aibou.Audio;
using Aibou.Cinematics.Movie;
using Aibou.Drawing;
using Aibou.Cinematics.Vector.Movie;
using Aibou.Plugin.FFmpeg;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Media)]
public sealed class VectorMovieExportIntegrationTests
{
    [Fact]
    public async Task Render_ExportsSynchronizedMediaAndReusesOnlyVerifiedReachableShots()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "vector-movie-" + Guid.NewGuid().ToString("N"));
        string assets = Path.Combine(root, "assets");
        string output = Path.Combine(root, "output");
        Directory.CreateDirectory(assets);
        try
        {
            string preexistingWorkDirectory = Path.Combine(output, ".vector-movie-work");
            Directory.CreateDirectory(preexistingWorkDirectory);
            File.WriteAllText(Path.Combine(preexistingWorkDirectory, "keep.txt"), "keep");
            File.WriteAllText(Path.Combine(assets, "first.bin"), "first");
            File.WriteAllText(Path.Combine(assets, "second.bin"), "second");
            File.WriteAllBytes(Path.Combine(assets, "voice.wav"), Wav16PcmDecoder.CreateSilentWav(48_000, 1, 200));
            VectorDocument document = CreateDocument();

            var progress = new ProgressRecorder();
            VectorMovieExportResult first = VectorMovieExport.Render(document, assets, output, Draw, progress);
            Assert.Equal(3, first.RenderedFrames);
            Assert.Equal(0, first.ReusedFrames);
            Assert.True(File.Exists(first.MoviePath));
            Assert.True(File.Exists(first.AudioPath));
            Assert.Equal(44 + 12_000, new FileInfo(first.AudioPath).Length);
            Wav16PcmData decodedAudio = Wav16PcmDecoder.Decode(File.ReadAllBytes(first.AudioPath));
            Assert.Equal(48_000, decodedAudio.SampleRate);
            Assert.Equal(1, decodedAudio.Channels);
            Assert.Equal(6_000, decodedAudio.SampleFrameCount);
            Assert.Contains(progress.Stages, stage => stage == MovieExportStage.MixingAudio);
            Assert.Contains(progress.Stages, stage => stage == MovieExportStage.Completed);
            Assert.Equal("keep", File.ReadAllText(Path.Combine(preexistingWorkDirectory, "keep.txt")));

            var ffmpeg = new FfmpegMediaBackend();
            FfmpegVideoSource png = await ffmpeg.OpenVideoAsync(first.Shots[0].FramePaths[0]);
            using (Aibou.Media.MediaBuffer decodedPng = await png.ReadFrameAsync(0))
            {
                ReadOnlySpan<byte> color = decodedPng.Data.Span;
                Assert.Equal(255, color[0]);
                Assert.Equal(0, color[1]);
                Assert.Equal(0, color[2]);
                Assert.InRange(color[3], 127, 128);
            }

            FfmpegVideoSource movie = await ffmpeg.OpenVideoAsync(first.MoviePath);
            Assert.Equal(3, movie.Metadata.FrameCount);

            VectorMovieExportResult second = VectorMovieExport.Render(document, assets, output, Draw);
            Assert.Equal(3, second.ReusedFrames);
            Assert.Equal(0, second.RenderedFrames);
            Assert.True(second.AudioReused);
            Assert.True(second.MovieReused);
            Assert.All(second.Shots, shot => Assert.True(shot.Reused));

            File.WriteAllText(Path.Combine(assets, "second.bin"), "changed");
            VectorMovieExportResult changed = VectorMovieExport.Render(document, assets, output, Draw);
            Assert.Equal(2, changed.ReusedFrames);
            Assert.Equal(1, changed.RenderedFrames);
            Assert.True(changed.Shots[0].Reused);
            Assert.False(changed.Shots[1].Reused);
            Assert.True(changed.AudioReused);
            Assert.False(changed.MovieReused);

            File.WriteAllBytes(changed.Shots[0].FramePaths[0], [1, 2, 3]);
            VectorMovieExportResult corrupted = VectorMovieExport.Render(document, assets, output, Draw);
            Assert.Equal(2, corrupted.RenderedFrames);
            Assert.Equal(1, corrupted.ReusedFrames);
            Assert.False(corrupted.Shots[0].Reused);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static VectorDocument CreateDocument() => new()
    {
        Width = 8,
        Height = 4,
        Fps = 24,
        Symbols =
        [
            new VectorArtwork
            {
                Id = "first",
                Layers = [new VectorLayer { Id = "layer-a", Cels = [new VectorCel { Id = "cel-a", Image = "first.bin" }] }],
            },
            new VectorArtwork
            {
                Id = "second",
                Layers = [new VectorLayer { Id = "layer-b", Cels = [new VectorCel { Id = "cel-b", Image = "second.bin" }] }],
            },
        ],
        Shots =
        [
            new VectorShot { Id = "one", Symbol = "first", Frames = 2, Audio = "voice.wav" },
            new VectorShot { Id = "two", Symbol = "second", Frames = 1 },
        ],
    };

    private static void Draw(IDrawingCanvas canvas, string shotId, int frame)
    {
        DrawingColor color = shotId switch
        {
            "one" => new DrawingColor(1, 0, 0, 0.5f),
            "two" => DrawingColor.Green,
            _ => throw new InvalidOperationException($"Unexpected draw ID '{shotId}'."),
        };
        canvas.FillRect(new DrawingRect(frame, 0, 3, 4), DrawingBrush.Solid(color));
    }

    private sealed class ProgressRecorder : IProgress<MovieExportProgress>
    {
        public List<MovieExportStage> Stages { get; } = [];

        public void Report(MovieExportProgress value) => Stages.Add(value.Stage);
    }
}
