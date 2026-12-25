using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aibou.Audio.Mixing;
using Aibou.Core.Time;

namespace Aibou.Cinematics.Movie;

/// <summary>Headless, sequential movie export with exact frame/sample boundaries and resumable output manifests.</summary>
public sealed class MovieExporter
{
    private const int ManifestVersion = 3;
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

    /// <summary>Synchronously exports while pumping offline I/O and returning captured evaluator continuations to this calling thread.</summary>
    public MovieExportResult Export(MovieExportOptions options, IProgress<MovieExportProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        SynchronizationContext? previousContext = SynchronizationContext.Current;
        using var ownerContext = new OwnerThreadSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(ownerContext);
        try
        {
            Task<MovieExportResult> task = ExportAsync(options, progress, cancellationToken);
            ownerContext.Run(task);
            return task.GetAwaiter().GetResult();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }

    /// <summary>Asynchronously exports named camera/pass images, one PCM16 WAV, and a validated resumable manifest.</summary>
    public async Task<MovieExportResult> ExportAsync(MovieExportOptions options, IProgress<MovieExportProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        (long[] cuts, MovieOutputJob[] outputJobs) = ValidateAndNormalize(options);
        ValidateCapabilities(outputJobs);
        long startFrame = options.StartFrame;
        long warmupStart = checked(startFrame - options.WarmupFrames);
        long endFrame = checked(startFrame + options.FrameCount);
        string outputDirectory = Path.GetFullPath(options.OutputDirectory);
        string manifestPath = Path.Combine(outputDirectory, "movie.manifest.json");
        string extension = options.ImageFormat == MovieImageFormat.Png ? ".png" : ".exr";
        string planHash = ComputePlanHash(options, cuts, outputJobs);
        string? legacyPlanHash = options.RenderScale == 1 && outputJobs.Length == 1 && IsLegacyDefaultJob(outputJobs[0]) ? ComputeLegacyV2PlanHash(options, cuts) : null;
        Directory.CreateDirectory(outputDirectory);

        MovieManifest manifest;
        if (File.Exists(manifestPath))
        {
            if (!options.Resume)
            {
                throw new IOException("Output already has a movie manifest. Set Resume=true to continue the validated export.");
            }

            manifest = await ReadAndValidateManifestAsync(manifestPath, outputDirectory, startFrame, options.FrameCount, planHash, legacyPlanHash, options.PngDisplayTransformFingerprint, extension, outputJobs, cancellationToken);
        }
        else
        {
            if (options.Resume && Directory.EnumerateFiles(outputDirectory, "*", SearchOption.AllDirectories).Any())
            {
                throw new IOException("Cannot resume: output files exist but movie.manifest.json is missing.");
            }

            if (!options.Resume && Directory.EnumerateFiles(outputDirectory, "*", SearchOption.AllDirectories).Any())
            {
                throw new IOException("Output directory is not empty.");
            }

            manifest = new MovieManifest
            {
                Version = ManifestVersion,
                PlanHash = planHash,
                PngDisplayTransformFingerprint = options.PngDisplayTransformFingerprint,
            };
            await WriteManifestAtomicAsync(manifestPath, manifest, cancellationToken);
        }

        string audioPath = Path.Combine(outputDirectory, "audio.wav");
        long resumedFrames = manifest.Frames.Count / outputJobs.Length;
        int renderWidth = options.Width * options.RenderScale;
        int renderHeight = options.Height * options.RenderScale;
        float[] sample = new float[checked(renderWidth * renderHeight * 4)];
        float[] accumulated = new float[options.Width * options.Height * 4];
        var pathsByJob = new string[outputJobs.Length][];
        for (int i = 0; i < outputJobs.Length; i++)
        {
            pathsByJob[i] = new string[checked((int)options.FrameCount)];
        }

        int combinedSampleCount = checked(options.Supersampling * options.SpatialSamples);
        float inverseSamples = 1.0f / combinedSampleCount / options.RenderScale / options.RenderScale;
        long previousFrame = long.MinValue;

        for (long frame = warmupStart; frame < endFrame; frame++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool isWarmup = frame < startFrame;
            long outputIndex = isWarmup ? -1 : frame - startFrame;
            bool alreadyRendered = !isWarmup && outputIndex < resumedFrames;
            bool writeOutput = !isWarmup && !alreadyRendered;
            bool isCut = Array.BinarySearch(cuts, frame) >= 0;
            bool discontinuity = previousFrame == long.MinValue || previousFrame + 1 != frame;
            var frameRecords = new List<MovieFileRecord>(writeOutput ? outputJobs.Length : 0);

            for (int jobIndex = 0; jobIndex < outputJobs.Length; jobIndex++)
            {
                MovieOutputJob job = outputJobs[jobIndex];
                if (writeOutput)
                {
                    Array.Clear(accumulated);
                }

                for (int subframe = 0; subframe < options.Supersampling; subframe++)
                {
                    double shutterTime = frame + options.ShutterOffset + ((subframe + 0.5) / options.Supersampling * options.ShutterFraction);
                    double timeSeconds = shutterTime * options.FrameRate.Denominator / options.FrameRate.Numerator;
                    for (int spatialSample = 0; spatialSample < options.SpatialSamples; spatialSample++)
                    {
                        GetSpatialSampleOffset(spatialSample, options.SpatialSamples, out float offsetX, out float offsetY);
                        var context = new MovieSampleContext(
                            frame,
                            options.FrameRate,
                            subframe,
                            options.Supersampling,
                            spatialSample,
                            options.SpatialSamples,
                            offsetX,
                            offsetY,
                            timeSeconds,
                            isCut,
                            isWarmup,
                            jobIndex == 0 && (discontinuity || isCut) && subframe == 0 && spatialSample == 0)
                        {
                            OutputName = job.OutputName,
                            CameraName = job.CameraName,
                            RenderPassName = job.RenderPassName,
                        };
                        MovieExportStage stage = isWarmup ? MovieExportStage.WarmingUp : alreadyRendered ? MovieExportStage.ReplayingHistory : MovieExportStage.RenderingFrame;
                        long completed = isWarmup ? 0 : alreadyRendered ? outputIndex : resumedFrames;
                        progress?.Report(new MovieExportProgress(stage, frame, completed, options.FrameCount, subframe));
                        await _evaluator.EvaluateAsync(context, renderWidth, renderHeight, sample, cancellationToken);
                        if (writeOutput)
                        {
                            Accumulate(sample, accumulated, options);
                        }
                    }
                }

                if (isWarmup)
                {
                    continue;
                }

                string jobDirectory = GetJobDirectory(outputDirectory, job);
                string finalPath = Path.Combine(jobDirectory, FrameName(frame, extension));
                pathsByJob[jobIndex][outputIndex] = finalPath;
                if (alreadyRendered)
                {
                    continue;
                }

                for (int i = 0; i < accumulated.Length; i += 4)
                {
                    float alpha = accumulated[i + 3];
                    float rgbWeight = options.RenderScale == 1 ? inverseSamples : (alpha > 0 ? 1f / alpha : 0);
                    accumulated[i] *= rgbWeight;
                    accumulated[i + 1] *= rgbWeight;
                    accumulated[i + 2] *= rgbWeight;
                    accumulated[i + 3] = alpha * inverseSamples;
                }

                Directory.CreateDirectory(jobDirectory);
                string pendingPath = finalPath + ".pending";
                cancellationToken.ThrowIfCancellationRequested();
                await using (var stream = new FileStream(pendingPath, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    if (options.ImageFormat == MovieImageFormat.Png)
                    {
                        options.PngDisplayTransform?.Invoke(accumulated, options.Width, options.Height);
                        MovieImageWriter.WritePng(stream, accumulated, options.Width, options.Height);
                    }
                    else
                    {
                        MovieImageWriter.WriteExrHalf(stream, accumulated, options.Width, options.Height);
                    }

                    await stream.FlushAsync(cancellationToken);
                }

                cancellationToken.ThrowIfCancellationRequested();
                File.Move(pendingPath, finalPath, overwrite: true);
                frameRecords.Add(new MovieFileRecord
                {
                    OutputName = job.OutputName,
                    Name = FrameName(frame, extension),
                    Sha256 = await ComputeHashAsync(finalPath, cancellationToken),
                });
            }

            previousFrame = frame;
            if (isWarmup || alreadyRendered)
            {
                continue;
            }

            manifest.Frames.AddRange(frameRecords);
            await WriteManifestAtomicAsync(manifestPath, manifest, cancellationToken);
            progress?.Report(new MovieExportProgress(MovieExportStage.RenderingFrame, frame, manifest.Frames.Count / outputJobs.Length, options.FrameCount, options.Supersampling - 1));
        }

        long firstAudioSample = options.FrameRate.ConvertFloor(startFrame, new FrameRate(options.AudioSampleRate));
        long finalAudioSample = options.FrameRate.ConvertFloor(endFrame, new FrameRate(options.AudioSampleRate));
        long audioFrames = checked(finalAudioSample - firstAudioSample);
        if (manifest.Audio is null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await MixWaveAsync(audioPath, audioFrames, options.AudioSampleRate, options.AudioBlockFrames, options.FrameCount, progress, cancellationToken);
            manifest.Audio = new MovieFileRecord { Name = "audio.wav", Sha256 = await ComputeHashAsync(audioPath, cancellationToken) };
            await WriteManifestAtomicAsync(manifestPath, manifest, cancellationToken);
        }

        var outputs = new MovieOutputResult[outputJobs.Length];
        for (int i = 0; i < outputJobs.Length; i++)
        {
            MovieOutputJob job = outputJobs[i];
            outputs[i] = new MovieOutputResult(job.OutputName, job.CameraName, job.RenderPassName, Array.AsReadOnly(pathsByJob[i]), options.FrameCount - resumedFrames, resumedFrames);
        }

        progress?.Report(new MovieExportProgress(MovieExportStage.Completed, endFrame - 1, options.FrameCount, options.FrameCount));
        return new MovieExportResult(manifestPath, audioPath, options.FrameCount - resumedFrames, resumedFrames, outputs[0].FramePaths)
        {
            Outputs = Array.AsReadOnly(outputs),
        };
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
            results[i] = await new MovieExporter(job.Evaluator, job.AudioMixer).ExportAsync(job.Options, progress, cancellationToken);
        }

        return results;
    }

    private static void Accumulate(float[] sample, float[] output, MovieExportOptions options)
    {
        int scale = options.RenderScale;
        if (scale == 1)
        {
            for (int i = 0; i < output.Length; i++)
            {
                output[i] += sample[i];
            }

            return;
        }

        // Filter straight RGBA in premultiplied form to keep invisible colors out of edge pixels.
        int source = 0;
        for (int y = 0; y < options.Height * scale; y++)
        {
            int target = y / scale * options.Width * 4;
            for (int x = 0; x < options.Width; x++, target += 4)
            {
                for (int dx = 0; dx < scale; dx++, source += 4)
                {
                    float alpha = sample[source + 3];
                    output[target] += sample[source] * alpha;
                    output[target + 1] += sample[source + 1] * alpha;
                    output[target + 2] += sample[source + 2] * alpha;
                    output[target + 3] += alpha;
                }
            }
        }
    }

    private static (long[] Cuts, MovieOutputJob[] OutputJobs) ValidateAndNormalize(MovieExportOptions options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(options.OutputDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.SequenceFingerprint);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.AudioFingerprint);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.FrameCount);
        ArgumentOutOfRangeException.ThrowIfNegative(options.WarmupFrames);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Supersampling);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.SpatialSamples);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.AudioSampleRate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.AudioBlockFrames);
        if (options.FrameRate.Numerator <= 0 || options.FrameRate.Denominator <= 0)
        {
            throw new ArgumentException("FrameRate must be initialized.", nameof(options));
        }

        if (!double.IsFinite(options.ShutterFraction) || options.ShutterFraction < 0 || options.ShutterFraction > 1 || !double.IsFinite(options.ShutterOffset))
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Shutter fraction must be in [0, 1] and offset must be finite.");
        }

        if (options.ImageFormat is not MovieImageFormat.Png and not MovieImageFormat.OpenExrHalf)
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }

        ArgumentNullException.ThrowIfNull(options.PngDisplayTransformFingerprint);
        if (options.PngDisplayTransform is null)
        {
            if (options.PngDisplayTransformFingerprint.Length != 0)
            {
                throw new ArgumentException("A PNG display-transform fingerprint requires a configured display transform.", nameof(options));
            }
        }
        else
        {
            if (options.ImageFormat != MovieImageFormat.Png)
            {
                throw new ArgumentException("PNG display transforms can only be used with PNG output.", nameof(options));
            }

            ArgumentException.ThrowIfNullOrWhiteSpace(options.PngDisplayTransformFingerprint);
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.RenderScale);
        _ = checked(options.Width * options.Height * 4 * options.RenderScale * options.RenderScale);
        _ = checked((int)options.FrameCount);
        _ = checked(options.Supersampling * options.SpatialSamples);
        long firstFrame = checked(options.StartFrame - options.WarmupFrames);
        long endFrame = checked(options.StartFrame + options.FrameCount);
        double lastFrame = endFrame - 1;
        double maximumSampleFrame = Math.Max(Math.Abs((double)firstFrame), Math.Abs(lastFrame)) + Math.Abs(options.ShutterOffset) + 1;
        if (!double.IsFinite(maximumSampleFrame * options.FrameRate.Denominator / options.FrameRate.Numerator))
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Shutter settings produce non-finite sample times.");
        }

        ArgumentNullException.ThrowIfNull(options.CutFrames);
        long[] cuts = options.CutFrames.Order().ToArray();
        for (int i = 0; i < cuts.Length; i++)
        {
            if (cuts[i] < firstFrame || cuts[i] >= endFrame || (i > 0 && cuts[i] == cuts[i - 1]))
            {
                throw new ArgumentException("Cut frames must be unique frame indices in [StartFrame - WarmupFrames, StartFrame + FrameCount).", nameof(options));
            }
        }

        ArgumentNullException.ThrowIfNull(options.OutputJobs);
        MovieOutputJob[] jobs = options.OutputJobs.ToArray();
        if (jobs.Length == 0)
        {
            throw new ArgumentException("At least one camera/render-pass output job is required.", nameof(options));
        }

        var outputNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (MovieOutputJob? job in jobs)
        {
            if (job is null)
            {
                throw new ArgumentException("Output jobs cannot contain null entries.", nameof(options));
            }

            ArgumentNullException.ThrowIfNull(job.OutputName);
            ArgumentException.ThrowIfNullOrWhiteSpace(job.CameraName);
            ArgumentException.ThrowIfNullOrWhiteSpace(job.RenderPassName);
            if (job.OutputName.Length > 0 && (job.OutputName is "." or ".." || job.OutputName.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-' && character != '_')))
            {
                throw new ArgumentException("OutputName must be empty or contain only ASCII letters, digits, '-' and '_'.", nameof(options));
            }

            if (!outputNames.Add(job.OutputName))
            {
                throw new ArgumentException($"OutputName '{job.OutputName}' is duplicated.", nameof(options));
            }
        }

        long firstAudioSample = options.FrameRate.ConvertFloor(options.StartFrame, new FrameRate(options.AudioSampleRate));
        long finalAudioSample = options.FrameRate.ConvertFloor(endFrame, new FrameRate(options.AudioSampleRate));
        long audioFrames = checked(finalAudioSample - firstAudioSample);
        if (audioFrames > (uint.MaxValue - 36) / 4)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "PCM16 WAV exceeds the RIFF size limit.");
        }

        return (cuts, jobs);
    }

    private void ValidateCapabilities(MovieOutputJob[] jobs)
    {
        MovieEvaluatorCapabilities capabilities = _evaluator.Capabilities ?? throw new NotSupportedException("The sample evaluator did not declare camera/render-pass capabilities.");
        foreach (MovieOutputJob job in jobs)
        {
            bool cameraSupported = capabilities.CameraNames.Contains(job.CameraName);
            bool passSupported = capabilities.RenderPassNames.Contains(job.RenderPassName);
            if (!cameraSupported || !passSupported)
            {
                string unsupported = string.Join(", ", new[]
                {
                    cameraSupported ? null : $"camera '{job.CameraName}'",
                    passSupported ? null : $"render pass '{job.RenderPassName}'",
                }.Where(value => value is not null));
                throw new NotSupportedException($"Output '{job.OutputName}' requests unsupported {unsupported}; no outputs were started.");
            }
        }
    }

    private static string ComputePlanHash(MovieExportOptions options, long[] cuts, MovieOutputJob[] jobs)
    {
        using var buffer = new MemoryStream();
        using (var writer = new BinaryWriter(buffer, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true), leaveOpen: true))
        {
            writer.Write(ManifestVersion);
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
            writer.Write(cuts.Length);
            foreach (long cut in cuts)
            {
                writer.Write(cut);
            }

            writer.Write(jobs.Length);
            foreach (MovieOutputJob job in jobs)
            {
                writer.Write(job.OutputName);
                writer.Write(job.CameraName);
                writer.Write(job.RenderPassName);
            }

            if (options.PngDisplayTransform is not null)
            {
                writer.Write("PngDisplayTransform");
                writer.Write(options.PngDisplayTransformFingerprint);
            }

            // Preserve the original v3 fingerprint for native-resolution exports.
            if (options.RenderScale != 1)
            {
                writer.Write(options.RenderScale);
            }

            writer.Flush();
        }

        return Convert.ToHexString(SHA256.HashData(buffer.GetBuffer().AsSpan(0, checked((int)buffer.Length))));
    }

    private static string ComputeLegacyV2PlanHash(MovieExportOptions options, long[] cuts)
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
            writer.Write(cuts.Length);
            foreach (long cut in cuts)
            {
                writer.Write(cut);
            }

            writer.Flush();
        }

        return Convert.ToHexString(SHA256.HashData(buffer.GetBuffer().AsSpan(0, checked((int)buffer.Length))));
    }

    private static bool IsLegacyDefaultJob(MovieOutputJob job) =>
        job.OutputName.Length == 0 &&
        StringComparer.Ordinal.Equals(job.CameraName, "main") &&
        StringComparer.Ordinal.Equals(job.RenderPassName, "beauty");

    private static string GetJobDirectory(string outputDirectory, MovieOutputJob job) => job.OutputName.Length == 0 ? outputDirectory : Path.Combine(outputDirectory, job.OutputName);

    private static void GetSpatialSampleOffset(int index, int count, out float x, out float y)
    {
        if (count == 1)
        {
            x = 0;
            y = 0;
            return;
        }

        int sample = index + 1;
        x = (float)(Halton(sample, 2) - 0.5);
        y = (float)(Halton(sample, 3) - 0.5);
    }

    private static double Halton(int index, int radix)
    {
        double result = 0;
        double fraction = 1.0 / radix;
        while (index > 0)
        {
            result += (index % radix) * fraction;
            index /= radix;
            fraction /= radix;
        }

        return result;
    }

    private static string FrameName(long frame, string extension) => "frame_" + frame.ToString("D8", CultureInfo.InvariantCulture) + extension;

    private static async Task<MovieManifest> ReadAndValidateManifestAsync(string path, string directory, long startFrame, long frameCount, string planHash, string? legacyPlanHash, string pngDisplayTransformFingerprint, string extension, MovieOutputJob[] jobs, CancellationToken cancellationToken)
    {
        MovieManifest? manifest;
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
            using JsonDocument document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            JsonElement root = document.RootElement;
            int version = root.GetProperty("Version").GetInt32();
            manifest = new MovieManifest
            {
                Version = version,
                PlanHash = root.GetProperty("PlanHash").GetString() ?? string.Empty,
                PngDisplayTransformFingerprint = root.TryGetProperty("PngDisplayTransformFingerprint", out JsonElement transformFingerprint)
                    ? transformFingerprint.GetString() ?? string.Empty
                    : string.Empty,
                Frames = root.GetProperty("Frames").EnumerateArray().Select(record => ReadRecord(record, allowMissingOutputName: version == 2)).ToList(),
                Audio = root.TryGetProperty("Audio", out JsonElement audio) && audio.ValueKind != JsonValueKind.Null ? ReadRecord(audio, allowMissingOutputName: version == 2) : null,
            };
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            throw new InvalidDataException("Movie manifest is malformed.", exception);
        }

        bool currentManifest = manifest.Version == ManifestVersion && StringComparer.Ordinal.Equals(manifest.PlanHash, planHash);
        bool legacyManifest = manifest.Version == 2 && legacyPlanHash is not null && StringComparer.Ordinal.Equals(manifest.PlanHash, legacyPlanHash);
        if ((!currentManifest && !legacyManifest) ||
            !StringComparer.Ordinal.Equals(manifest.PngDisplayTransformFingerprint, pngDisplayTransformFingerprint) ||
            manifest.Frames is null ||
            manifest.Frames.Count % jobs.Length != 0 ||
            manifest.Frames.Count / jobs.Length > frameCount)
        {
            throw new InvalidDataException("Movie manifest does not match the requested export plan.");
        }

        long completedFrames = manifest.Frames.Count / jobs.Length;
        for (int frame = 0; frame < completedFrames; frame++)
        {
            for (int jobIndex = 0; jobIndex < jobs.Length; jobIndex++)
            {
                MovieFileRecord record = manifest.Frames[(frame * jobs.Length) + jobIndex];
                MovieOutputJob job = jobs[jobIndex];
                string expected = FrameName(checked(startFrame + frame), extension);
                if (!StringComparer.Ordinal.Equals(record.OutputName, job.OutputName) || !StringComparer.Ordinal.Equals(record.Name, expected))
                {
                    throw new InvalidDataException("Movie manifest outputs are not a contiguous ordered prefix.");
                }

                await ValidateFileAsync(directory, record, cancellationToken);
            }
        }

        if (manifest.Audio is not null)
        {
            if (manifest.Audio.OutputName.Length != 0 || !StringComparer.Ordinal.Equals(manifest.Audio.Name, "audio.wav"))
            {
                throw new InvalidDataException("Movie manifest audio path is invalid.");
            }

            await ValidateFileAsync(directory, manifest.Audio, cancellationToken);
        }

        if (legacyManifest)
        {
            manifest.Version = ManifestVersion;
            manifest.PlanHash = planHash;
            await WriteManifestAtomicAsync(path, manifest, cancellationToken);
        }

        return manifest;
    }

    private static async Task ValidateFileAsync(string directory, MovieFileRecord record, CancellationToken cancellationToken)
    {
        string path = record.OutputName.Length == 0 ? Path.Combine(directory, record.Name) : Path.Combine(directory, record.OutputName, record.Name);
        if (!File.Exists(path) || !StringComparer.OrdinalIgnoreCase.Equals(await ComputeHashAsync(path, cancellationToken), record.Sha256))
        {
            throw new InvalidDataException($"Manifest output is missing or has changed: {record.Name}");
        }
    }

    private static async Task<string> ComputeHashAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken)).ToUpperInvariant();
    }

    private static MovieFileRecord ReadRecord(JsonElement element, bool allowMissingOutputName) => new()
    {
        OutputName = element.TryGetProperty("OutputName", out JsonElement outputName)
            ? outputName.GetString() ?? string.Empty
            : allowMissingOutputName
                ? string.Empty
                : throw new InvalidDataException("Movie manifest record is missing OutputName."),
        Name = element.GetProperty("Name").GetString() ?? string.Empty,
        Sha256 = element.GetProperty("Sha256").GetString() ?? string.Empty,
    };

    private static void WriteRecord(Utf8JsonWriter writer, MovieFileRecord record)
    {
        writer.WriteStartObject();
        writer.WriteString("OutputName", record.OutputName);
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
            writer.WriteString("PngDisplayTransformFingerprint", manifest.PngDisplayTransformFingerprint);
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
            await writer.FlushAsync(cancellationToken);
            await stream.FlushAsync(cancellationToken);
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

            await stream.WriteAsync(pcm.AsMemory(0, count * 4), cancellationToken);
            writtenFrames += count;
            progress?.Report(new MovieExportProgress(MovieExportStage.MixingAudio, totalFrames - 1, totalFrames, totalFrames));
        }

        await stream.FlushAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        await stream.DisposeAsync();
        File.Move(pendingPath, path, overwrite: true);
    }

    private sealed class OwnerThreadSynchronizationContext : SynchronizationContext, IDisposable
    {
        private readonly int _ownerThreadId = Environment.CurrentManagedThreadId;
        private readonly System.Collections.Concurrent.ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _queue = new();
        private readonly AutoResetEvent _posted = new(false);

        public override void Post(SendOrPostCallback callback, object? state)
        {
            _queue.Enqueue((callback, state));
            _posted.Set();
        }

        public override void Send(SendOrPostCallback callback, object? state)
        {
            if (Environment.CurrentManagedThreadId == _ownerThreadId)
            {
                callback(state);
                return;
            }

            using var completed = new ManualResetEventSlim();
            Post(_ =>
            {
                try
                {
                    callback(state);
                }
                finally
                {
                    completed.Set();
                }
            }, null);
            completed.Wait();
        }

        public override SynchronizationContext CreateCopy() => this;

        public void Run(Task task)
        {
            while (!task.IsCompleted)
            {
                if (_queue.TryDequeue(out var work))
                {
                    work.Callback(work.State);
                }
                else
                {
                    _posted.WaitOne();
                }
            }
        }

        public void Dispose() => _posted.Dispose();
    }

    private sealed class MovieManifest
    {
        public int Version { get; set; }
        public string PlanHash { get; set; } = string.Empty;
        public string PngDisplayTransformFingerprint { get; set; } = string.Empty;
        public List<MovieFileRecord> Frames { get; set; } = [];
        public MovieFileRecord? Audio { get; set; }
    }

    private sealed class MovieFileRecord
    {
        public string OutputName { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Sha256 { get; set; } = string.Empty;
    }
}
