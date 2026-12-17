using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aibou.Animation.Vector;
using Aibou.Audio.Mixing;
using Aibou.Cinematics.Movie;
using Aibou.Core.Time;
using Aibou.Drawing;
using Aibou.Drawing.Software;
using Aibou.Plugin.FFmpeg;

namespace Aibou.Cinematics.Vector.Movie;

/// <summary>Exports a vector document as shot-organized PNG frames, synchronized PCM dialogue, and an MP4.</summary>
public static class VectorMovieExport
{
    private const int CacheVersion = 2;
    private const int AudioSampleRate = 48_000;
    private const string DefaultCacheIdentity = "vector-movie-default-draw-v1";

    /// <summary>
    /// Synchronously renders the document, reusing verified per-shot images and final outputs when their content hashes match.
    /// Dialogue stems are decoded by FFmpeg and aligned to the exact 48 kHz sample boundaries for each shot.
    /// </summary>
    public static VectorMovieExportResult Render(
        VectorDocument document,
        string assetDirectory,
        string outputDirectory,
        Action<IDrawingCanvas, string, int> draw,
        IProgress<MovieExportProgress>? progress = null,
        string cacheIdentity = DefaultCacheIdentity)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(draw);
        ArgumentException.ThrowIfNullOrWhiteSpace(assetDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheIdentity);
        if (!FfmpegMediaBackend.IsSupported)
        {
            throw new PlatformNotSupportedException("Vector movie encoding requires the desktop FFmpeg process provider.");
        }
        VectorDocumentEditor.Validate(document);
        if (document.Shots.Count == 0)
        {
            throw new ArgumentException("The vector document has no shots.", nameof(document));
        }

        string assetsRoot = Path.GetFullPath(assetDirectory);
        string outputRoot = Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(assetsRoot);
        Directory.CreateDirectory(outputRoot);
        string manifestPath = Path.Combine(outputRoot, "vector-movie-manifest.json");
        string audioPath = Path.Combine(outputRoot, "dialogue.wav");
        string moviePath = Path.Combine(outputRoot, "movie.mp4");
        ExportManifest? previous = ReadManifest(manifestPath);
        string renderingIdentity = cacheIdentity;
        (Dictionary<string, byte[]> serializedArtworks, Dictionary<string, byte[]> serializedShots) =
            GetSerializedDocumentParts(document);
        var shotPlans = new List<ShotPlan>(document.Shots.Count);
        foreach (VectorShot shot in document.Shots)
        {
            shotPlans.Add(CreateShotPlan(document, shot, serializedArtworks, serializedShots, assetsRoot, renderingIdentity));
        }

        int totalFrames = checked(document.Shots.Sum(shot => shot.Frames));
        var shotResults = new List<VectorMovieShotResult>(shotPlans.Count);
        int completedFrames = 0;
        int renderedFrames = 0;
        int reusedFrames = 0;
        int renderedShots = 0;
        int reusedShots = 0;

        string workDirectory = CreateOwnedWorkDirectory(outputRoot);
        string sequenceDirectory = Path.Combine(workDirectory, "frames");
        try
        {
            for (int shotIndex = 0; shotIndex < shotPlans.Count; shotIndex++)
            {
                ShotPlan plan = shotPlans[shotIndex];
                string shotDirectory = Path.Combine(outputRoot, "shots", $"{shotIndex:D4}-{SafeSegment(plan.Shot.Id)}");
                Directory.CreateDirectory(shotDirectory);
                string[] paths = Enumerable.Range(0, plan.Shot.Frames)
                    .Select(frame => Path.Combine(shotDirectory, $"frame_{frame:D6}.png"))
                    .ToArray();

                ShotCache? cachedShot = FindCachedShot(previous, plan, paths);
                bool cacheHit = cachedShot is not null;
                if (cacheHit)
                {
                    reusedShots++;
                    reusedFrames += plan.Shot.Frames;
                }
                else
                {
                    renderedShots++;
                    string shotWorkDirectory = Path.Combine(workDirectory, $"shot-{shotIndex:D6}");
                    var options = new MovieExportOptions
                    {
                        OutputDirectory = shotWorkDirectory,
                        SequenceFingerprint = plan.Fingerprint,
                        AudioFingerprint = "temporary-silence",
                        Width = document.Width,
                        Height = document.Height,
                        FrameRate = new FrameRate(document.Fps),
                        FrameCount = plan.Shot.Frames,
                        AudioSampleRate = AudioSampleRate,
                    };
                    using var evaluator = new SoftwareShotEvaluator(document.Width, document.Height, plan.Shot.Id, draw);
                    var offsetProgress = new OffsetProgress(progress, completedFrames, totalFrames);
                    MovieExportResult rendered = new MovieExporter(evaluator, new AudioMixer())
                        .Export(options, offsetProgress);
                    for (int frame = 0; frame < paths.Length; frame++)
                    {
                        File.Copy(rendered.FramePaths[frame], paths[frame], overwrite: true);
                        renderedFrames++;
                        completedFrames++;
                    }
                }

                if (cacheHit)
                {
                    completedFrames += plan.Shot.Frames;
                    progress?.Report(new MovieExportProgress(MovieExportStage.RenderingFrame,
                        completedFrames - 1, completedFrames, totalFrames));
                }

                shotResults.Add(new VectorMovieShotResult(plan.Shot.Id, plan.Shot.Symbol, paths, plan.Fingerprint, cacheHit));
            }

            var backend = new FfmpegMediaBackend();
            string audioFingerprint = ComputeAudioFingerprint(shotPlans, document.Fps);
            bool audioCached = VerifyCachedFile(previous?.Audio, previous?.AudioFingerprint, audioFingerprint, audioPath);
            if (!audioCached)
            {
                progress?.Report(new MovieExportProgress(MovieExportStage.MixingAudio, completedFrames, completedFrames, totalFrames));
                WriteSynchronizedWav(backend, shotPlans, document.Fps, assetsRoot, audioPath, workDirectory);
            }

            string audioFileHash = HashFile(audioPath);
            string movieFingerprint = ComputeMovieFingerprint(document, shotPlans, renderingIdentity, audioFingerprint);
            bool movieCached = VerifyCachedFile(previous?.Movie, previous?.MovieFingerprint, movieFingerprint, moviePath);
            if (!movieCached)
            {
                Directory.CreateDirectory(sequenceDirectory);
                int globalFrame = 0;
                foreach (VectorMovieShotResult shot in shotResults)
                {
                    foreach (string framePath in shot.FramePaths)
                    {
                        File.Copy(framePath, Path.Combine(sequenceDirectory, $"frame_{globalFrame++:D8}.png"), overwrite: true);
                    }
                }

                backend.EncodePngSequenceAsync(
                    Path.Combine(sequenceDirectory, "frame_%08d.png"),
                    moviePath,
                    new FrameRate(document.Fps),
                    0,
                    totalFrames,
                    audioPath: audioPath).GetAwaiter().GetResult();
            }

            string movieFileHash = HashFile(moviePath);
            var manifest = new ExportManifest
            {
                Version = CacheVersion,
                Width = document.Width,
                Height = document.Height,
                Fps = document.Fps,
                Shots = shotResults.Select(shot => new ShotCache
                {
                    Id = shot.Id,
                    Fingerprint = shot.ContentFingerprint,
                    Frames = shot.FramePaths.Select(path => new FileCache(path, HashFile(path))).ToArray(),
                }).ToArray(),
                AudioFingerprint = audioFingerprint,
                Audio = new FileCache(audioPath, audioFileHash),
                MovieFingerprint = movieFingerprint,
                Movie = new FileCache(moviePath, movieFileHash),
            };
            WriteManifestAtomically(manifestPath, manifest);
            progress?.Report(new MovieExportProgress(MovieExportStage.Completed, totalFrames, totalFrames, totalFrames));
            return new VectorMovieExportResult(moviePath, audioPath, manifestPath, totalFrames, renderedFrames,
                reusedFrames, renderedShots, reusedShots, audioCached, movieCached, shotResults);
        }
        finally
        {
            if (Directory.Exists(workDirectory))
            {
                Directory.Delete(workDirectory, recursive: true);
            }
        }
    }

    private static ShotPlan CreateShotPlan(
        VectorDocument document,
        VectorShot shot,
        Dictionary<string, byte[]> serializedArtworks,
        Dictionary<string, byte[]> serializedShots,
        string assetsRoot,
        string renderingIdentity)
    {
        var reachable = document.ForShot(shot.Id).Symbols;
        var assetPaths = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var artwork in reachable)
        {
            foreach (VectorCel cel in artwork.Layers.SelectMany(layer => layer.Cels))
            {
                if (!string.IsNullOrWhiteSpace(cel.Image))
                {
                    assetPaths.Add(cel.Image);
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(shot.Audio))
        {
            assetPaths.Add(shot.Audio);
        }

        var assets = assetPaths.Select(path =>
        {
            string resolved = ResolveAssetPath(assetsRoot, path);
            return new AssetHash(path, HashFile(resolved), resolved);
        }).ToArray();

        byte[] shotBytes = serializedShots[shot.Id];
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(hash, BitConverter.GetBytes(document.Version));
        Append(hash, BitConverter.GetBytes(document.Width));
        Append(hash, BitConverter.GetBytes(document.Height));
        Append(hash, BitConverter.GetBytes(document.Fps));
        Append(hash, Encoding.UTF8.GetBytes(renderingIdentity));
        Append(hash, shotBytes);
        foreach (var artwork in reachable)
        {
            Append(hash, serializedArtworks[artwork.Id]);
        }

        foreach (AssetHash asset in assets)
        {
            Append(hash, Encoding.UTF8.GetBytes(asset.RelativePath));
            Append(hash, Encoding.UTF8.GetBytes(asset.Hash));
        }

        return new ShotPlan(shot, Convert.ToHexString(hash.GetHashAndReset()), assets);
    }

    private static (Dictionary<string, byte[]> Artworks, Dictionary<string, byte[]> Shots) GetSerializedDocumentParts(VectorDocument document)
    {
        using JsonDocument serialized = JsonDocument.Parse(document.Serialize());
        var artworks = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (JsonElement element in serialized.RootElement.GetProperty(nameof(VectorDocument.Symbols)).EnumerateArray())
        {
            artworks.Add(element.GetProperty(nameof(VectorArtwork.Id)).GetString()!, Encoding.UTF8.GetBytes(element.GetRawText()));
        }

        var shots = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (JsonElement element in serialized.RootElement.GetProperty(nameof(VectorDocument.Shots)).EnumerateArray())
        {
            shots.Add(element.GetProperty(nameof(VectorShot.Id)).GetString()!, Encoding.UTF8.GetBytes(element.GetRawText()));
        }

        return (artworks, shots);
    }

    private static string ResolveAssetPath(string assetsRoot, string assetPath)
    {
        string relative = assetPath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        string fullPath = Path.GetFullPath(Path.Combine(assetsRoot, relative));
        string rootWithSeparator = assetsRoot.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
            ? assetsRoot
            : assetsRoot + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!fullPath.StartsWith(rootWithSeparator, comparison))
        {
            throw new ArgumentException($"Asset path '{assetPath}' escapes the asset directory.", nameof(assetPath));
        }

        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException($"Reachable vector asset '{assetPath}' was not found.", fullPath);
        }

        return fullPath;
    }

    private static ShotCache? FindCachedShot(ExportManifest? manifest, ShotPlan plan, string[] paths)
    {
        ShotCache? cached = manifest?.Shots.FirstOrDefault(shot => shot.Id == plan.Shot.Id);
        if (cached is null || cached.Fingerprint != plan.Fingerprint || cached.Frames.Length != paths.Length)
        {
            return null;
        }

        for (int i = 0; i < paths.Length; i++)
        {
            if (!string.Equals(Path.GetFullPath(cached.Frames[i].Path), Path.GetFullPath(paths[i]), StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(paths[i]) ||
                !string.Equals(HashFile(paths[i]), cached.Frames[i].Sha256, StringComparison.Ordinal))
            {
                return null;
            }
        }

        return cached;
    }

    private static string ComputeAudioFingerprint(IReadOnlyList<ShotPlan> shots, int fps)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(hash, BitConverter.GetBytes(fps));
        foreach (ShotPlan plan in shots)
        {
            Append(hash, Encoding.UTF8.GetBytes(plan.Shot.Id));
            Append(hash, BitConverter.GetBytes(plan.Shot.Frames));
            Append(hash, Encoding.UTF8.GetBytes(plan.Shot.Audio ?? string.Empty));
            foreach (AssetHash asset in plan.Assets.Where(asset => asset.RelativePath == plan.Shot.Audio))
            {
                Append(hash, Encoding.UTF8.GetBytes(asset.Hash));
            }
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static void WriteSynchronizedWav(
        FfmpegMediaBackend backend,
        IReadOnlyList<ShotPlan> shots,
        int fps,
        string assetsRoot,
        string audioPath,
        string workDirectory)
    {
        var frameRate = new FrameRate(fps);
        long totalFrames = shots.Sum(shot => (long)shot.Shot.Frames);
        int totalSamples = checked((int)frameRate.ConvertFloor(totalFrames, new FrameRate(AudioSampleRate)));
        long dataBytes = checked((long)totalSamples * sizeof(short));
        string work = Path.Combine(workDirectory, "audio");
        Directory.CreateDirectory(work);
        try
        {
            using var output = new FileStream(audioPath + ".tmp", FileMode.Create, FileAccess.ReadWrite, FileShare.None);
            WriteWavHeader(output, dataBytes);
            output.SetLength(44 + dataBytes);
            long timelineFrame = 0;
            for (int shotIndex = 0; shotIndex < shots.Count; shotIndex++)
            {
                ShotPlan plan = shots[shotIndex];
                long sampleStart = frameRate.ConvertFloor(timelineFrame, new FrameRate(AudioSampleRate));
                timelineFrame += plan.Shot.Frames;
                long sampleEnd = frameRate.ConvertFloor(timelineFrame, new FrameRate(AudioSampleRate));
                if (!string.IsNullOrWhiteSpace(plan.Shot.Audio))
                {
                    string source = ResolveAssetPath(assetsRoot, plan.Shot.Audio);
                    string pcmPath = Path.Combine(work, $"{shotIndex:D6}.pcm");
                    backend.DecodeAudioToPcmAsync(source, pcmPath, AudioSampleRate, 1).GetAwaiter().GetResult();
                    using var pcm = new FileStream(pcmPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    long bytesToCopy = Math.Min(pcm.Length, checked((sampleEnd - sampleStart) * sizeof(short)));
                    output.Position = checked(44 + sampleStart * sizeof(short));
                    CopyExactly(pcm, output, bytesToCopy);
                }
            }

            output.Flush(flushToDisk: true);
            output.Dispose();
            File.Move(audioPath + ".tmp", audioPath, overwrite: true);
        }
        finally
        {
            string temporaryAudio = audioPath + ".tmp";
            if (File.Exists(temporaryAudio))
            {
                File.Delete(temporaryAudio);
            }
        }
    }

    private static void CopyExactly(Stream input, Stream output, long bytes)
    {
        byte[] buffer = new byte[64 * 1024];
        while (bytes > 0)
        {
            int read = input.Read(buffer, 0, (int)Math.Min(buffer.Length, bytes));
            if (read == 0)
            {
                break;
            }

            output.Write(buffer, 0, read);
            bytes -= read;
        }
    }

    private static void WriteWavHeader(Stream stream, long dataLength)
    {
        Span<byte> header = stackalloc byte[44];
        "RIFF"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..], checked((uint)(36 + dataLength)));
        "WAVEfmt "u8.CopyTo(header[8..]);
        BinaryPrimitives.WriteUInt32LittleEndian(header[16..], 16);
        BinaryPrimitives.WriteUInt16LittleEndian(header[20..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(header[22..], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(header[24..], AudioSampleRate);
        BinaryPrimitives.WriteUInt32LittleEndian(header[28..], AudioSampleRate * 2);
        BinaryPrimitives.WriteUInt16LittleEndian(header[32..], 2);
        BinaryPrimitives.WriteUInt16LittleEndian(header[34..], 16);
        "data"u8.CopyTo(header[36..]);
        BinaryPrimitives.WriteUInt32LittleEndian(header[40..], checked((uint)dataLength));
        stream.Write(header);
    }

    private static string ComputeMovieFingerprint(
        VectorDocument document,
        IReadOnlyList<ShotPlan> shots,
        string renderingIdentity,
        string audioFingerprint)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(hash, BitConverter.GetBytes(document.Version));
        Append(hash, BitConverter.GetBytes(document.Width));
        Append(hash, BitConverter.GetBytes(document.Height));
        Append(hash, BitConverter.GetBytes(document.Fps));
        Append(hash, Encoding.UTF8.GetBytes(renderingIdentity));
        Append(hash, Encoding.UTF8.GetBytes(audioFingerprint));
        foreach (ShotPlan shot in shots)
        {
            Append(hash, Encoding.UTF8.GetBytes(shot.Fingerprint));
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static bool VerifyCachedFile(FileCache? file, string? cachedFingerprint, string fingerprint, string path) =>
        file is not null &&
        cachedFingerprint == fingerprint &&
        string.Equals(Path.GetFullPath(file.Path), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase) &&
        File.Exists(path) &&
        string.Equals(HashFile(path), file.Sha256, StringComparison.Ordinal);

    private static ExportManifest? ReadManifest(string path)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
            JsonElement root = document.RootElement;
            var manifest = new ExportManifest
            {
                Version = root.GetProperty("Version").GetInt32(),
                Width = root.GetProperty("Width").GetInt32(),
                Height = root.GetProperty("Height").GetInt32(),
                Fps = root.GetProperty("Fps").GetInt32(),
                Shots = root.GetProperty("Shots").EnumerateArray().Select(shot => new ShotCache
                {
                    Id = shot.GetProperty("Id").GetString()!,
                    Fingerprint = shot.GetProperty("Fingerprint").GetString()!,
                    Frames = shot.GetProperty("Frames").EnumerateArray().Select(ReadFileCache).ToArray(),
                }).ToArray(),
                AudioFingerprint = root.GetProperty("AudioFingerprint").GetString(),
                Audio = ReadFileCache(root.GetProperty("Audio")),
                MovieFingerprint = root.GetProperty("MovieFingerprint").GetString(),
                Movie = ReadFileCache(root.GetProperty("Movie")),
            };
            return manifest.Version == CacheVersion ? manifest : null;
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException or KeyNotFoundException)
        {
            return null;
        }
    }

    private static void WriteManifestAtomically(string path, ExportManifest manifest)
    {
        string temporaryPath = path + ".tmp";
        using (var stream = File.Create(temporaryPath))
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("Version", manifest.Version);
            writer.WriteNumber("Width", manifest.Width);
            writer.WriteNumber("Height", manifest.Height);
            writer.WriteNumber("Fps", manifest.Fps);
            writer.WriteStartArray("Shots");
            foreach (ShotCache shot in manifest.Shots)
            {
                writer.WriteStartObject();
                writer.WriteString("Id", shot.Id);
                writer.WriteString("Fingerprint", shot.Fingerprint);
                writer.WriteStartArray("Frames");
                foreach (FileCache frame in shot.Frames)
                {
                    WriteFileCache(writer, frame);
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteString("AudioFingerprint", manifest.AudioFingerprint);
            WriteFileCache(writer, "Audio", manifest.Audio);
            writer.WriteString("MovieFingerprint", manifest.MovieFingerprint);
            WriteFileCache(writer, "Movie", manifest.Movie);
            writer.WriteEndObject();
        }

        File.Move(temporaryPath, path, overwrite: true);
    }

    private static FileCache ReadFileCache(JsonElement element) =>
        new(element.GetProperty("Path").GetString()!, element.GetProperty("Sha256").GetString()!);

    private static void WriteFileCache(Utf8JsonWriter writer, FileCache file)
    {
        writer.WriteStartObject();
        writer.WriteString("Path", file.Path);
        writer.WriteString("Sha256", file.Sha256);
        writer.WriteEndObject();
    }

    private static void WriteFileCache(Utf8JsonWriter writer, string propertyName, FileCache? file)
    {
        writer.WritePropertyName(propertyName);
        if (file is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            WriteFileCache(writer, file);
        }
    }

    private static string HashFile(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void Append(IncrementalHash hash, byte[] value)
    {
        hash.AppendData(value);
        hash.AppendData([0]);
    }

    private static string SafeSegment(string value)
    {
        char[] chars = value.Select(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' ? character : '_').ToArray();
        return chars.Length == 0 ? "shot" : new string(chars);
    }

    private static string CreateOwnedWorkDirectory(string outputRoot)
    {
        for (int attempt = 0; attempt < 8; attempt++)
        {
            string path = Path.Combine(outputRoot, $".vector-movie-work-{Guid.NewGuid():N}");
            if (Directory.Exists(path) || File.Exists(path))
            {
                continue;
            }

            try
            {
                Directory.CreateDirectory(path);
                return path;
            }
            catch (IOException) when (Directory.Exists(path) || File.Exists(path))
            {
                continue;
            }
        }

        throw new IOException("Could not allocate a unique vector movie work directory.");
    }

    private sealed class OffsetProgress(IProgress<MovieExportProgress>? progress, int frameOffset, int totalFrames)
        : IProgress<MovieExportProgress>
    {
        public void Report(MovieExportProgress value)
        {
            progress?.Report(new MovieExportProgress(value.Stage, frameOffset + value.FrameIndex,
                frameOffset + value.CompletedFrames, totalFrames, value.SubframeIndex));
        }
    }

    private sealed class SoftwareShotEvaluator : IMovieSampleEvaluator, IDisposable
    {
        private readonly SoftwareDrawingDevice _device = new();
        private readonly IDrawingTarget _target;
        private readonly string _shotId;
        private readonly Action<IDrawingCanvas, string, int> _draw;
        private readonly byte[] _pixels;
        private bool _disposed;

        public SoftwareShotEvaluator(int width, int height, string shotId, Action<IDrawingCanvas, string, int> draw)
        {
            _target = _device.CreateTarget(width, height);
            _pixels = new byte[checked(width * height * 4)];
            _shotId = shotId;
            _draw = draw;
        }

        public ValueTask EvaluateAsync(
            MovieSampleContext context,
            int width,
            int height,
            Memory<float> linearRgba,
            CancellationToken cancellationToken)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            using (IDrawingCanvas canvas = _target.CreateCanvas())
            {
                canvas.Clear(DrawingColor.Transparent);
                _draw(canvas, _shotId, checked((int)context.FrameIndex));
            }

            if (!_target.TryReadPixels(_pixels, checked(width * 4)))
            {
                throw new InvalidOperationException("The software drawing target could not read its rendered pixels.");
            }

            Span<float> destination = linearRgba.Span;
            for (int pixelIndex = 0; pixelIndex < _pixels.Length; pixelIndex += 4)
            {
                float alpha = _pixels[pixelIndex + 3] / 255f;
                float inverseAlpha = alpha > 0 ? 1f / alpha : 0;
                destination[pixelIndex] = Math.Clamp(_pixels[pixelIndex] / 255f * inverseAlpha, 0, 1);
                destination[pixelIndex + 1] = Math.Clamp(_pixels[pixelIndex + 1] / 255f * inverseAlpha, 0, 1);
                destination[pixelIndex + 2] = Math.Clamp(_pixels[pixelIndex + 2] / 255f * inverseAlpha, 0, 1);
                destination[pixelIndex + 3] = alpha;
            }

            return ValueTask.CompletedTask;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _target.Dispose();
            _device.Dispose();
        }
    }

    private sealed record AssetHash(string RelativePath, string Hash, string FullPath);
    private sealed record ShotPlan(VectorShot Shot, string Fingerprint, AssetHash[] Assets);

    private sealed class ExportManifest
    {
        public int Version { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int Fps { get; set; }
        public ShotCache[] Shots { get; set; } = [];
        public string? AudioFingerprint { get; set; }
        public FileCache? Audio { get; set; }
        public string? MovieFingerprint { get; set; }
        public FileCache? Movie { get; set; }
    }

    private sealed class ShotCache
    {
        public string Id { get; set; } = string.Empty;
        public string Fingerprint { get; set; } = string.Empty;
        public FileCache[] Frames { get; set; } = [];
    }

    private sealed record FileCache(string Path, string Sha256);
}
