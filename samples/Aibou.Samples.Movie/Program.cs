using System.Numerics;
using Aibou.Audio.Mixing;
using Aibou.Cinematics.Movie;
using Aibou.Core.Time;

bool exr = args.Contains("--exr", StringComparer.Ordinal);
string output = Path.Combine(AppContext.BaseDirectory, exr ? "movie-sample-exr" : "movie-sample");
bool resume = args.Contains("--resume", StringComparer.Ordinal);
var mixer = new AudioMixer();
const int audioRate = 48000;
float[] tone = new float[audioRate * 2];
for (int i = 0; i < tone.Length / 2; i++)
{
    float sample = MathF.Sin(i * (2 * MathF.PI * 220 / audioRate)) * 0.15f;
    tone[i * 2] = sample;
    tone[(i * 2) + 1] = sample;
}

mixer.Play(tone, 2, audioRate, AudioMixPlayParams.Default);
var options = new MovieExportOptions
{
    OutputDirectory = output,
    SequenceFingerprint = "sample-gradient-v1",
    AudioFingerprint = "sample-tone-220hz-v1",
    Width = 96,
    Height = 54,
    FrameRate = new FrameRate(24),
    FrameCount = 12,
    Supersampling = 2,
    AudioSampleRate = audioRate,
    ImageFormat = exr ? MovieImageFormat.OpenExrHalf : MovieImageFormat.Png,
    CutFrames = [6],
    OutputJobs =
    [
        new MovieOutputJob { OutputName = "wide-beauty", CameraName = "wide", RenderPassName = "beauty" },
        new MovieOutputJob { OutputName = "close-depth", CameraName = "close", RenderPassName = "depth" },
    ],
    Resume = resume,
};
var exporter = new MovieExporter(new GradientEvaluator(), mixer);
MovieExportResult result = await exporter.ExportAsync(options, new ConsoleProgress());
Console.WriteLine($"Frames: {result.FramePaths.Count}, rendered: {result.RenderedFrames}, resumed: {result.ResumedFrames}");
Console.WriteLine($"Manifest: {result.ManifestPath}");
Console.WriteLine($"Audio: {result.AudioPath}");

sealed class ConsoleProgress : IProgress<MovieExportProgress>
{
    private (MovieExportStage Stage, long Frame)? _last;

    public void Report(MovieExportProgress value)
    {
        var current = (value.Stage, value.FrameIndex);
        if (_last == current)
        {
            return;
        }

        _last = current;
        Console.WriteLine($"{value.Stage}: frame {value.FrameIndex + 1}/{value.TotalFrames}");
    }
}

sealed class GradientEvaluator : IMovieSampleEvaluator
{
    public MovieEvaluatorCapabilities Capabilities { get; } = new(["wide", "close"], ["beauty", "depth"]);

    public ValueTask EvaluateAsync(MovieSampleContext context, int width, int height, Memory<float> linearRgba, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Span<float> pixels = linearRgba.Span;
        float phase = (float)context.TimeSeconds;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int p = (y * width + x) * 4;
                float horizontal = x / (float)(width - 1);
                float vertical = y / (float)(height - 1);
                if (context.RenderPassName == "depth")
                {
                    pixels[p] = pixels[p + 1] = pixels[p + 2] = 0.1f + 0.8f * vertical;
                }
                else
                {
                    pixels[p] = context.CameraName == "wide" ? horizontal : 1 - horizontal;
                    pixels[p + 1] = vertical;
                    pixels[p + 2] = 0.25f + 0.15f * MathF.Sin(phase * 2 * MathF.PI);
                }

                pixels[p + 3] = 1;
            }
        }

        return ValueTask.CompletedTask;
    }
}
