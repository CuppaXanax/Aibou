using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aibou.Audio.Mixing;
using Aibou.Core.Time;

namespace Aibou.Cinematics.Movie;

/// <summary>Headless, sequential movie export with exact frame/sample boundaries and resumable output manifests.</summary>
public sealed class MovieExporter
{
    private const int ManifestVersion = 1;
    private readonly IMovieSampleEvaluator _evaluator;
    private readonly AudioMixer _audioMixer;

    /// <summary>Creates an exporter with borrowed evaluator and mixer instances; neither is disposed.</summary>
    public MovieExporter(IMovieSampleEvaluator evaluator, AudioMixer audioMixer)
    {
        ArgumentNullException.ThrowIfNull(evaluator);
        ArgumentNullException.ThrowIfNull(audioMixer);
        _evaluator = evaluator;
        _audioMixer = audioMixer;
    }

    /// <summary>Exports frames, a PCM16 WAV, and a validated resumable manifest.</summary>
    public async Task<MovieExportResult> ExportAsync(MovieExportOptions options, IProgress<MovieExportProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        long[] cuts = ValidateAndNormalize(options);
        string outputDirectory = Path.GetFullPath(options.OutputDirectory);
        string manifestPath = Path.Combine(outputDirectory, "movie.manifest.json");
        string extension = options.ImageFormat == MovieImageFormat.Png ? ".png" : ".exr";
        string planHash = ComputePlanHash(options, cuts);
        Directory.CreateDirectory(outputDirectory);

        MovieManifest manifest;
        if (File.Exists(manifestPath))
        {
            if (!options.Resume)
            {
                throw new IOException("Output already has a movie manifest. Set Resume=true to continue the validated export.");
            }

            manifest = await ReadAndValidateManifestAsync(manifestPath, outputDirectory, options.FrameCount, planHash, extension, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            if (options.Resume && Directory.EnumerateFiles(outputDirectory).Any())
            {
                throw new IOException("Cannot resume: output files exist but movie.manifest.json is missing.");
            }

            if (!options.Resume && Directory.EnumerateFiles(outputDirectory).Any())
            {
                throw new IOException("Output directory is not empty.");
            }

            manifest = new MovieManifest { Version = ManifestVersion, PlanHash = planHash };
            await WriteManifestAtomicAsync(manifestPath, manifest, cancellationToken).ConfigureAwait(false);
        }

        string audioPath = Path.Combine(outputDirectory, "audio.wav");
        string[] framePaths = new string[checked((int)options.FrameCount)];
        long resumedFrames = manifest.Frames.Count;
        float[] sample = new float[checked(options.Width * options.Height * 4)];
        float[] accumulated = new float[sample.Length];
        long previousFrame = -2;

        for (long frame = 0; frame < options.FrameCount; frame++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool alreadyRendered = frame < resumedFrames;
            Array.Clear(accumulated);
            for (int subframe = 0; subframe < options.Supersampling; subframe++)
            {
                bool cut = Array.BinarySearch(cuts, frame) >= 0;
                bool reset = frame == 0 || cut || previousFrame != frame - 1;
                var context = new MovieSampleContext(
                    frame,
                    options.FrameRate,
                    subframe,
                    options.Supersampling,
                    (frame + ((subframe + 0.5) / options.Supersampling)) * options.FrameRate.Denominator / options.FrameRate.Numerator,
                    cut,
                    reset && subframe == 0);
                progress?.Report(new MovieExportProgress(alreadyRendered ? MovieExportStage.ReplayingHistory : MovieExportStage.RenderingFrame, frame, alreadyRendered ? frame : manifest.Frames.Count, options.FrameCount, subframe));
                await _evaluator.EvaluateAsync(context, options.Width, options.Height, sample, cancellationToken).ConfigureAwait(false);
                if (!alreadyRendered)
                {
                    for (int i = 0; i < accumulated.Length; i++)
                    {
                        accumulated[i] += sample[i];
                    }
                }
            }

            previousFrame = frame;
            if (alreadyRendered)
            {
                framePaths[frame] = Path.Combine(outputDirectory, FrameName(frame, extension));
                continue;
            }

            float inverseSamples = 1.0f / options.Supersampling;
            for (int i = 0; i < accumulated.Length; i++)
            {
                accumulated[i] *= inverseSamples;
            }

            string finalPath = Path.Combine(outputDirectory, FrameName(frame, extension));
            string pendingPath = finalPath + ".pending";
            cancellationToken.ThrowIfCancellationRequested();
            await using (var stream = new FileStream(pendingPath, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                if (options.ImageFormat == MovieImageFormat.Png)
                {
                    MovieImageWriter.WritePng(stream, accumulated, options.Width, options.Height);
                }
                else
                {
                    MovieImageWriter.WriteExrHalf(stream, accumulated, options.Width, options.Height);
                }

                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(pendingPath, finalPath, overwrite: true);
            manifest.Frames.Add(new MovieFileRecord { Name = FrameName(frame, extension), Sha256 = await ComputeHashAsync(finalPath, cancellationToken).ConfigureAwait(false) });
            await WriteManifestAtomicAsync(manifestPath, manifest, cancellationToken).ConfigureAwait(false);
            framePaths[frame] = finalPath;
            progress?.Report(new MovieExportProgress(MovieExportStage.RenderingFrame, frame, manifest.Frames.Count, options.FrameCount, options.Supersampling - 1));
        }

        long audioFrames = options.FrameRate.ConvertFloor(options.FrameCount, new FrameRate(options.AudioSampleRate));
        if (manifest.Audio is null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await MixWaveAsync(audioPath, audioFrames, options.AudioSampleRate, options.AudioBlockFrames, options.FrameCount, progress, cancellationToken).ConfigureAwait(false);
            manifest.Audio = new MovieFileRecord { Name = "audio.wav", Sha256 = await ComputeHashAsync(audioPath, cancellationToken).ConfigureAwait(false) };
            await WriteManifestAtomicAsync(manifestPath, manifest, cancellationToken).ConfigureAwait(false);
        }

        progress?.Report(new MovieExportProgress(MovieExportStage.Completed, options.FrameCount - 1, options.FrameCount, options.FrameCount));
        return new MovieExportResult(manifestPath, audioPath, options.FrameCount - resumedFrames, resumedFrames, framePaths);
    }

    /// <summary>Exports independent jobs sequentially; each job owns its supplied borrowed mixer/evaluator references.</summary>
    public static async Task<IReadOnlyList<MovieExportResult>> ExportBatchAsync(IEnumerable<MovieExportJob> jobs, IProgress<MovieExportProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        MovieExportJob[] batch = jobs.ToArray();
        var results = new MovieExportResult[batch.Length];
        for (int i = 0; i < batch.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            MovieExportJob job = batch[i] ?? throw new ArgumentException("Batch jobs cannot contain null entries.", nameof(jobs));
            results[i] = await new MovieExporter(job.Evaluator, job.AudioMixer).ExportAsync(job.Options, progress, cancellationToken).ConfigureAwait(false);
        }

        return results;
    }

    private static long[] ValidateAndNormalize(MovieExportOptions options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(options.OutputDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.SequenceFingerprint);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.AudioFingerprint);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.FrameCount);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Supersampling);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.AudioSampleRate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.AudioBlockFrames);
        if (options.FrameRate.Numerator <= 0 || options.FrameRate.Denominator <= 0)
        {
            throw new ArgumentException("FrameRate must be initialized.", nameof(options));
        }

        if (options.ImageFormat is not MovieImageFormat.Png and not MovieImageFormat.OpenExrHalf)
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }

        int pixelFloats = checked(checked(options.Width * options.Height) * 4);
        _ = pixelFloats;
        _ = checked((int)options.FrameCount);
        ArgumentNullException.ThrowIfNull(options.CutFrames);
        long[] cuts = options.CutFrames.Order().ToArray();
        for (int i = 0; i < cuts.Length; i++)
        {
            if (cuts[i] < 0 || cuts[i] >= options.FrameCount || (i > 0 && cuts[i] == cuts[i - 1]))
            {
                throw new ArgumentException("Cut frames must be unique frame indices in [0, FrameCount).", nameof(options));
            }
        }

        long audioFrames = options.FrameRate.ConvertFloor(options.FrameCount, new FrameRate(options.AudioSampleRate));
        if (audioFrames > (uint.MaxValue - 36) / 4)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "PCM16 WAV exceeds the RIFF size limit.");
        }

        return cuts;
    }

    private static string ComputePlanHash(MovieExportOptions options, long[] cuts)
    {
        string canonical = string.Join('|',
            ManifestVersion,
            options.SequenceFingerprint,
            options.AudioFingerprint,
            options.Width,
            options.Height,
            options.FrameRate.Numerator,
            options.FrameRate.Denominator,
            options.FrameCount,
            options.Supersampling,
            options.AudioSampleRate,
            options.AudioBlockFrames,
            options.ImageFormat,
            string.Join(',', cuts));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToUpperInvariant();
    }

    private static string FrameName(long frame, string extension) => $"frame_{frame:D8}{extension}";

    private static async Task<MovieManifest> ReadAndValidateManifestAsync(string path, string directory, long frameCount, string planHash, string extension, CancellationToken cancellationToken)
    {
        MovieManifest? manifest;
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
            using JsonDocument document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            JsonElement root = document.RootElement;
            manifest = new MovieManifest
            {
                Version = root.GetProperty("Version").GetInt32(),
                PlanHash = root.GetProperty("PlanHash").GetString() ?? string.Empty,
                Frames = root.GetProperty("Frames").EnumerateArray().Select(ReadRecord).ToList(),
                Audio = root.TryGetProperty("Audio", out JsonElement audio) && audio.ValueKind != JsonValueKind.Null ? ReadRecord(audio) : null,
            };
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            throw new InvalidDataException("Movie manifest is malformed.", exception);
        }

        if (manifest.Version != ManifestVersion || !StringComparer.Ordinal.Equals(manifest.PlanHash, planHash) || manifest.Frames is null || manifest.Frames.Count > frameCount)
        {
            throw new InvalidDataException("Movie manifest does not match the requested export plan.");
        }

        for (int i = 0; i < manifest.Frames.Count; i++)
        {
            MovieFileRecord record = manifest.Frames[i];
            string expected = FrameName(i, extension);
            if (!StringComparer.Ordinal.Equals(record.Name, expected))
            {
                throw new InvalidDataException("Movie manifest frames are not a contiguous ordered prefix.");
            }

            await ValidateFileAsync(directory, record, cancellationToken).ConfigureAwait(false);
        }

        if (manifest.Audio is not null)
        {
            if (!StringComparer.Ordinal.Equals(manifest.Audio.Name, "audio.wav"))
            {
                throw new InvalidDataException("Movie manifest audio path is invalid.");
            }

            await ValidateFileAsync(directory, manifest.Audio, cancellationToken).ConfigureAwait(false);
        }

        return manifest;
    }

    private static async Task ValidateFileAsync(string directory, MovieFileRecord record, CancellationToken cancellationToken)
    {
        string path = Path.Combine(directory, record.Name);
        if (!File.Exists(path) || !StringComparer.OrdinalIgnoreCase.Equals(await ComputeHashAsync(path, cancellationToken).ConfigureAwait(false), record.Sha256))
        {
            throw new InvalidDataException($"Manifest output is missing or has changed: {record.Name}");
        }
    }

    private static async Task<string> ComputeHashAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false)).ToUpperInvariant();
    }

    private static MovieFileRecord ReadRecord(JsonElement element) => new()
    {
        Name = element.GetProperty("Name").GetString() ?? string.Empty,
        Sha256 = element.GetProperty("Sha256").GetString() ?? string.Empty,
    };

    private static void WriteRecord(Utf8JsonWriter writer, MovieFileRecord record)
    {
        writer.WriteStartObject();
        writer.WriteString("Name", record.Name);
        writer.WriteString("Sha256", record.Sha256);
        writer.WriteEndObject();
    }

    private static async Task WriteManifestAtomicAsync(string path, MovieManifest manifest, CancellationToken cancellationToken)
    {
        string pendingPath = path + ".pending";
        await using (var stream = new FileStream(pendingPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan))
        {
            using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
            writer.WriteStartObject();
            writer.WriteNumber("Version", manifest.Version);
            writer.WriteString("PlanHash", manifest.PlanHash);
            writer.WriteStartArray("Frames");
            foreach (MovieFileRecord record in manifest.Frames)
            {
                WriteRecord(writer, record);
            }

            writer.WriteEndArray();
            if (manifest.Audio is null)
            {
                writer.WriteNull("Audio");
            }
            else
            {
                writer.WritePropertyName("Audio");
                WriteRecord(writer, manifest.Audio);
            }

            writer.WriteEndObject();
            await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
        File.Move(pendingPath, path, overwrite: true);
    }

    private async Task MixWaveAsync(string path, long audioFrames, int sampleRate, int blockFrames, long totalFrames, IProgress<MovieExportProgress>? progress, CancellationToken cancellationToken)
    {
        string pendingPath = path + ".pending";
        uint dataBytes = checked((uint)(audioFrames * 4));
        await using var stream = new FileStream(pendingPath, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using (var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
        {
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + dataBytes);
            writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)2);
            writer.Write(sampleRate);
            writer.Write(sampleRate * 4);
            writer.Write((short)4);
            writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(dataBytes);
        }

        int framesPerBlock = Math.Min(blockFrames, checked((int)Math.Min(audioFrames, int.MaxValue)));
        float[] mix = new float[checked(Math.Max(framesPerBlock, 1) * 2)];
        byte[] pcm = new byte[checked(Math.Max(framesPerBlock, 1) * 4)];
        long writtenFrames = 0;
        while (writtenFrames < audioFrames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int count = (int)Math.Min(framesPerBlock, audioFrames - writtenFrames);
            _audioMixer.MixFrame(mix.AsSpan(0, count * 2), sampleRate);
            for (int i = 0; i < count * 2; i++)
            {
                float value = Math.Clamp(float.IsFinite(mix[i]) ? mix[i] : 0, -1, 1);
                short quantized = (short)Math.Clamp((int)MathF.Round(value * 32767), short.MinValue, short.MaxValue);
                BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 2), quantized);
            }

            await stream.WriteAsync(pcm.AsMemory(0, count * 4), cancellationToken).ConfigureAwait(false);
            writtenFrames += count;
            progress?.Report(new MovieExportProgress(MovieExportStage.MixingAudio, totalFrames - 1, totalFrames, totalFrames));
        }

        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        await stream.DisposeAsync().ConfigureAwait(false);
        File.Move(pendingPath, path, overwrite: true);
    }

    private sealed class MovieManifest
    {
        public int Version { get; set; }
        public string PlanHash { get; set; } = string.Empty;
        public List<MovieFileRecord> Frames { get; set; } = [];
        public MovieFileRecord? Audio { get; set; }
    }

    private sealed class MovieFileRecord
    {
        public string Name { get; set; } = string.Empty;
        public string Sha256 { get; set; } = string.Empty;
    }
}
