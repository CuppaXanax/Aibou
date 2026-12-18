using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Aibou.Content.Cooking;
using Aibou.Content.Pak;
using Aibou.Core.Diagnostics;
using Aibou.Levels;
using Aibou.Levels.Prefabs;

namespace Aibou.Cooker;

internal sealed record CookDependency(string Path, string ResolvedPath, string ObjectSha256);
internal sealed record CookAsset(
    string SourcePath,
    string Path,
    string ObjectSha256,
    string SourceSha256,
    string CacheKey,
    string Cooker,
    int CookerVersion,
    string Target,
    CookDependency[] Dependencies);
internal sealed record CookManifest(int AibouCookVersion, string Target, string Configuration, CookAsset[] Assets);
internal sealed record PackageAsset(string Path, string ObjectSha256, string Cooker, CookDependency[] Dependencies, string Target);
internal sealed record PackageManifest(int AibouCookVersion, string Target, string PakSha256, PackageAsset[] Assets);

[JsonSerializable(typeof(CookManifest))]
[JsonSerializable(typeof(PackageManifest))]
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal partial class CookJson : JsonSerializerContext;

internal sealed class AssetCookException(string sourcePath, string message, Exception? inner = null)
    : IOException($"Cannot cook '{sourcePath}': {message}", inner)
{
    public string SourcePath { get; } = sourcePath;
}

public static class ContentCooker
{
    private const int Version = 1;
    private sealed class SourceAsset(
        string sourcePath,
        string fullPath,
        string cookedPath,
        IAssetCooker cooker,
        byte[] sourceBytes,
        string sourceSha256)
    {
        public string SourcePath { get; } = sourcePath;
        public string FullPath { get; } = fullPath;
        public string CookedPath { get; } = cookedPath;
        public IAssetCooker Cooker { get; } = cooker;
        public byte[] SourceBytes { get; } = sourceBytes;
        public string SourceSha256 { get; } = sourceSha256;
        public AssetCookDependency[] RawDependencies { get; set; } = [];
        public ResolvedDependency[] Dependencies { get; set; } = [];
        public string ObjectSha256 { get; set; } = string.Empty;
        public string CacheKey { get; set; } = string.Empty;
        public byte[] CookedBytes { get; set; } = [];
        public bool Reused { get; set; }
    }

    private sealed record ResolvedDependency(string Path, string ResolvedPath, SourceAsset Asset);

    public static async Task<(int Cooked, int Reused)> BuildAsync(
        string source,
        string output,
        string target,
        string configuration = "Release",
        CancellationToken cancellationToken = default)
    {
        Activity? activity = EngineDiagnostics.ActivitySource.HasListeners()
            ? EngineDiagnostics.ActivitySource.StartActivity("Aibou.ContentCook")
            : null;
        try
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(source);
            ArgumentException.ThrowIfNullOrWhiteSpace(output);
            if (target is not ("windows" or "linux" or "web"))
            {
                throw new ArgumentOutOfRangeException(nameof(target), target, "Target must be windows, linux, or web.");
            }

            if (configuration is not ("Debug" or "Release"))
            {
                throw new ArgumentOutOfRangeException(nameof(configuration), configuration, "Configuration must be Debug or Release.");
            }

            activity?.SetTag("aibou.cooker.source", Path.GetFullPath(source));
            activity?.SetTag("aibou.cooker.output", Path.GetFullPath(output));
            activity?.SetTag("aibou.cooker.target", target);
            (int cooked, int reused) = await BuildCoreAsync(source, output, target, configuration, cancellationToken).ConfigureAwait(false);
            activity?.SetTag("aibou.cooker.assets_cooked", cooked);
            activity?.SetTag("aibou.cooker.assets_reused", reused);
            return (cooked, reused);
        }
        catch (Exception exception)
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
            activity?.SetTag("exception.type", exception.GetType().FullName);
            throw;
        }
        finally
        {
            activity?.Stop();
        }
    }

    private static async Task<(int Cooked, int Reused)> BuildCoreAsync(
        string source,
        string output,
        string target,
        string configuration,
        CancellationToken cancellationToken)
    {
        source = Path.GetFullPath(source);
        output = Path.GetFullPath(output);
        if (!Directory.Exists(source))
        {
            throw new DirectoryNotFoundException($"Content directory '{source}' does not exist.");
        }

        string outputRelative = Path.GetRelativePath(source, output);
        if (!Path.IsPathRooted(outputRelative) && outputRelative != ".." &&
            !outputRelative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
        {
            throw new ArgumentException("Choose an output directory outside the content directory.");
        }

        string cookManifestPath = Path.Combine(output, "cook-manifest.json");
        CookManifest? previous = ReadCookManifest(cookManifestPath);
        var oldAssets = (previous?.Assets ?? []).ToDictionary(static asset => asset.SourcePath, PathComparer);
        AssetCookingPipeline pipeline = CreatePipeline();
        SourceAsset[] assets = DiscoverAssets(source, pipeline);
        var sourceMap = assets.ToDictionary(static asset => asset.SourcePath, PathComparer);
        var cookedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (SourceAsset asset in assets)
        {
            if (asset.CookedPath.Contains('\\') || !cookedPaths.Add(asset.CookedPath))
            {
                throw new AssetCookException(asset.SourcePath, $"Invalid or duplicate cooked path '{asset.CookedPath}'.");
            }

            try
            {
                asset.RawDependencies = asset.Cooker.GetDependencies(asset.SourceBytes)
                    .OrderBy(static dependency => dependency.Path, StringComparer.Ordinal)
                    .ToArray();
                asset.Dependencies = asset.RawDependencies
                    .Select(dependency => ResolveDependency(source, asset, dependency, pipeline, sourceMap))
                    .ToArray();
            }
            catch (AssetCookException)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw new AssetCookException(asset.SourcePath, exception.Message, exception);
            }
        }

        Directory.CreateDirectory(output);
        string objectDirectory = Path.Combine(output, "objects");
        string stagingDirectory = Path.Combine(output, ".cook-staging");
        Directory.CreateDirectory(objectDirectory);
        Directory.CreateDirectory(stagingDirectory);
        var manifestAssets = new List<CookAsset>(assets.Length);
        int reused = 0;
        try
        {
            var states = new Dictionary<string, byte>(PathComparer);
            foreach (SourceAsset asset in assets)
            {
                await CookAssetAsync(asset, source, output, target, configuration, pipeline, oldAssets, states, stagingDirectory, cancellationToken)
                    .ConfigureAwait(false);
                if (HashFile(asset.FullPath) != asset.SourceSha256)
                {
                    throw new AssetCookException(asset.SourcePath, "Source changed while cooking; retry the cook.");
                }

                if (asset.Reused)
                {
                    reused++;
                }

                CookDependency[] dependencies = asset.Dependencies
                    .Select(static dependency => new CookDependency(dependency.Path, dependency.ResolvedPath, dependency.Asset.ObjectSha256))
                    .OrderBy(static dependency => dependency.ResolvedPath, StringComparer.Ordinal)
                    .ToArray();
                manifestAssets.Add(new CookAsset(
                    asset.SourcePath,
                    asset.CookedPath,
                    asset.ObjectSha256,
                    asset.SourceSha256,
                    asset.CacheKey,
                    asset.Cooker.Name,
                    asset.Cooker.Version,
                    target,
                    dependencies));
            }

            await WritePackageAsync(output, target, assets, cancellationToken).ConfigureAwait(false);
            var cookManifest = new CookManifest(Version, target, configuration, [.. manifestAssets]);
            await WriteJsonAtomicallyAsync(cookManifestPath, cookManifest, CookJson.Default.CookManifest, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (Directory.Exists(stagingDirectory))
            {
                Directory.Delete(stagingDirectory, recursive: true);
            }
        }

        return (assets.Length - reused, reused);
    }

    private static AssetCookingPipeline CreatePipeline() =>
        new AssetCookingPipeline()
            .Register(new LevelCooker())
            .Register(new PrefabCooker())
            .Register(new MaterialCooker())
            .Register(new ValidatedPassthroughCooker("ImagePassthroughCooker", "texture", ".png", ".jpg", ".jpeg", ".tga", ".bmp"))
            .Register(new ValidatedPassthroughCooker("ModelPassthroughCooker", "model", ".glb", ".vrm", ".pmx"))
            .Register(new ValidatedPassthroughCooker("AudioPassthroughCooker", "audio", ".wav", ".ogg"));

    private static SourceAsset[] DiscoverAssets(string source, AssetCookingPipeline pipeline)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            IgnoreInaccessible = false
        };
        var assets = new List<SourceAsset>();
        foreach (string fullPath in Directory.EnumerateFiles(source, "*", options)
                     .OrderBy(static path => path, StringComparer.Ordinal))
        {
            string relative = Path.GetRelativePath(source, fullPath).Replace('\\', '/');
            IAssetCooker? cooker = pipeline.FindCooker(relative);
            if (cooker is null)
            {
                continue;
            }

            try
            {
                byte[] sourceBytes = File.ReadAllBytes(fullPath);
                assets.Add(new SourceAsset(
                    relative,
                    fullPath,
                    cooker.GetCookedRelativePath(relative).Replace('\\', '/'),
                    cooker,
                    sourceBytes,
                    HashBytes(sourceBytes)));
            }
            catch (Exception exception)
            {
                throw new AssetCookException(relative, exception.Message, exception);
            }
        }

        return [.. assets];
    }

    private static ResolvedDependency ResolveDependency(
        string sourceRoot,
        SourceAsset referencingAsset,
        AssetCookDependency dependency,
        AssetCookingPipeline pipeline,
        IReadOnlyDictionary<string, SourceAsset> assets)
    {
        if (string.IsNullOrWhiteSpace(dependency.Path) ||
            Path.IsPathRooted(dependency.Path) ||
            (dependency.Path.Length > 1 && char.IsLetter(dependency.Path[0]) && dependency.Path[1] == ':'))
        {
            throw new AssetCookException(referencingAsset.SourcePath, $"Reference '{dependency.Path}' must be a relative asset path.");
        }

        string relative = dependency.Path.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        string candidate = Path.GetFullPath(Path.Combine(sourceRoot, Path.GetDirectoryName(referencingAsset.SourcePath.Replace('/', Path.DirectorySeparatorChar)) ?? string.Empty, relative));
        string rootPrefix = Path.EndsInDirectorySeparator(sourceRoot) ? sourceRoot : sourceRoot + Path.DirectorySeparatorChar;
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!candidate.StartsWith(rootPrefix, comparison))
        {
            throw new AssetCookException(referencingAsset.SourcePath, $"Reference '{dependency.Path}' escapes the content source directory.");
        }

        string candidateRelative = Path.GetRelativePath(sourceRoot, candidate).Replace('\\', '/');
        var candidates = new List<string> { candidateRelative };
        if (dependency.ExpectedAssetType == "prefab" &&
            candidateRelative.EndsWith(PrefabCooker.CookedExtension, StringComparison.OrdinalIgnoreCase))
        {
            candidates.Add(candidateRelative + ".json");
        }

        foreach (string candidatePath in candidates.Distinct(PathComparer))
        {
            if (assets.TryGetValue(candidatePath, out SourceAsset? resolved))
            {
                if (!string.Equals(resolved.Cooker.AssetType, dependency.ExpectedAssetType, StringComparison.Ordinal))
                {
                    throw new AssetCookException(
                        referencingAsset.SourcePath,
                        $"Reference '{dependency.Path}' expects {dependency.ExpectedAssetType}, but '{candidatePath}' is {resolved.Cooker.AssetType}.");
                }

                return new ResolvedDependency(dependency.Path, resolved.SourcePath, resolved);
            }

            string fullCandidate = Path.Combine(sourceRoot, candidatePath.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(fullCandidate))
            {
                IAssetCooker? actual = pipeline.FindCooker(candidatePath);
                string actualKind = actual?.AssetType ?? "unsupported";
                throw new AssetCookException(
                    referencingAsset.SourcePath,
                    $"Reference '{dependency.Path}' expects {dependency.ExpectedAssetType}, but '{candidatePath}' is {actualKind}.");
            }
        }

        throw new AssetCookException(referencingAsset.SourcePath, $"Missing {dependency.ExpectedAssetType} reference '{dependency.Path}'.");
    }

    private static async Task CookAssetAsync(
        SourceAsset asset,
        string sourceRoot,
        string output,
        string target,
        string configuration,
        AssetCookingPipeline pipeline,
        IReadOnlyDictionary<string, CookAsset> oldAssets,
        Dictionary<string, byte> states,
        string stagingDirectory,
        CancellationToken cancellationToken)
    {
        if (states.TryGetValue(asset.SourcePath, out byte state))
        {
            if (state == 2)
            {
                return;
            }

            if (state == 1)
            {
                throw new AssetCookException(asset.SourcePath, "Asset dependency cycle detected.");
            }
        }

        states[asset.SourcePath] = 1;
        using Activity? activity = EngineDiagnostics.ActivitySource.HasListeners()
            ? EngineDiagnostics.ActivitySource.StartActivity("Aibou.ContentCook.Asset")
            : null;
        activity?.SetTag("aibou.cooker.source", asset.SourcePath);
        activity?.SetTag("aibou.cooker.output", asset.CookedPath);
        activity?.SetTag("aibou.cooker.name", asset.Cooker.Name);
        activity?.SetTag("aibou.cooker.source_bytes", asset.SourceBytes.LongLength);
        foreach (ResolvedDependency dependency in asset.Dependencies.OrderBy(static item => item.ResolvedPath, StringComparer.Ordinal))
        {
            await CookAssetAsync(
                dependency.Asset,
                sourceRoot,
                output,
                target,
                configuration,
                pipeline,
                oldAssets,
                states,
                stagingDirectory,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        asset.CacheKey = CreateCacheKey(asset, target, configuration);
        if (oldAssets.TryGetValue(asset.SourcePath, out CookAsset? previous) &&
            previous.CacheKey == asset.CacheKey &&
            previous.Cooker == asset.Cooker.Name &&
            previous.CookerVersion == asset.Cooker.Version &&
            previous.Target == target)
        {
            string cachedObjectPath = GetObjectPathFromHash(output, previous.ObjectSha256);
            if (File.Exists(cachedObjectPath) && HashFile(cachedObjectPath) == previous.ObjectSha256)
            {
                asset.CookedBytes = await File.ReadAllBytesAsync(cachedObjectPath, cancellationToken).ConfigureAwait(false);
                asset.ObjectSha256 = previous.ObjectSha256;
                asset.Reused = true;
                activity?.SetTag("aibou.cooker.cache_hit", true);
                activity?.SetTag("aibou.cooker.cooked_bytes", asset.CookedBytes.LongLength);
                states[asset.SourcePath] = 2;
                return;
            }
        }

        try
        {
            string stageOutput = Path.Combine(stagingDirectory, asset.CookedPath.Replace('/', Path.DirectorySeparatorChar));
            AssetCookResult result = await pipeline.CookFileAsync(
                sourceRoot,
                asset.FullPath,
                stagingDirectory,
                target,
                forceRebuild: true,
                properties: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["configuration"] = configuration
                },
                cancellationToken).ConfigureAwait(false);
            _ = result;
            byte[] cookedBytes = await File.ReadAllBytesAsync(stageOutput, cancellationToken).ConfigureAwait(false);
            asset.CookedBytes = cookedBytes;
            asset.ObjectSha256 = HashBytes(cookedBytes);
            activity?.SetTag("aibou.cooker.cache_hit", false);
            activity?.SetTag("aibou.cooker.cooked_bytes", cookedBytes.LongLength);
            string finalObjectPath = GetObjectPathFromHash(output, asset.ObjectSha256);
            if (!File.Exists(finalObjectPath))
            {
                string tempObjectPath = finalObjectPath + "." + Path.GetRandomFileName();
                try
                {
                    await File.WriteAllBytesAsync(tempObjectPath, cookedBytes, cancellationToken).ConfigureAwait(false);
                    File.Move(tempObjectPath, finalObjectPath, overwrite: false);
                }
                catch (IOException) when (File.Exists(finalObjectPath))
                {
                    File.Delete(tempObjectPath);
                }
                finally
                {
                    if (File.Exists(tempObjectPath))
                    {
                        File.Delete(tempObjectPath);
                    }
                }
            }

            File.Delete(stageOutput);
        }
        catch (Exception exception) when (exception is not AssetCookException)
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
            throw new AssetCookException(asset.SourcePath, exception.Message, exception);
        }

        states[asset.SourcePath] = 2;
    }

    private static string CreateCacheKey(SourceAsset asset, string target, string configuration)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(hash, asset.SourceSha256);
        Append(hash, asset.Cooker.Name);
        Append(hash, asset.Cooker.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Append(hash, asset.CookedPath);
        Append(hash, target);
        Append(hash, configuration);
        foreach (ResolvedDependency dependency in asset.Dependencies.OrderBy(static item => item.ResolvedPath, StringComparer.Ordinal))
        {
            Append(hash, dependency.ResolvedPath);
            Append(hash, dependency.Asset.ObjectSha256);
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static void Append(IncrementalHash hash, string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        Span<byte> length = stackalloc byte[sizeof(int)];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(length, bytes.Length);
        hash.AppendData(length);
        hash.AppendData(bytes);
    }

    private static async Task WritePackageAsync(string output, string target, SourceAsset[] assets, CancellationToken cancellationToken)
    {
        string packageDirectory = Path.Combine(output, "package");
        string pakPath = Path.Combine(packageDirectory, "content.pak");
        string manifestPath = Path.Combine(packageDirectory, "manifest.json");
        if (File.Exists(pakPath) && !File.Exists(manifestPath))
        {
            throw new IOException($"Refusing to overwrite '{pakPath}' without its package manifest.");
        }

        string stagedPak = Path.Combine(output, ".content.pak.staged");
        string stagedManifest = Path.Combine(output, ".package-manifest.json.staged");
        try
        {
            var entries = assets
                .OrderBy(static asset => asset.CookedPath, StringComparer.Ordinal)
                .Select(static asset => (asset.CookedPath, asset.CookedBytes));
            await using (var stream = new FileStream(stagedPak, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true))
            {
                AibouPakArchive.Create(stream, entries, compress: target != "web");
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            string pakHash = HashFile(stagedPak);
            PackageAsset[] packageAssets = assets
                .OrderBy(static asset => asset.CookedPath, StringComparer.Ordinal)
                .Select(asset => new PackageAsset(
                    asset.CookedPath,
                    asset.ObjectSha256,
                    asset.Cooker.Name,
                    asset.Dependencies.Select(dependency =>
                            new CookDependency(dependency.Path, dependency.ResolvedPath, dependency.Asset.ObjectSha256))
                        .OrderBy(static dependency => dependency.ResolvedPath, StringComparer.Ordinal)
                        .ToArray(),
                    target))
                .ToArray();
            var packageManifest = new PackageManifest(Version, target, pakHash, packageAssets);
            await using (var stream = new FileStream(stagedManifest, FileMode.Create, FileAccess.Write, FileShare.None, 16 * 1024, useAsync: true))
            {
                await JsonSerializer.SerializeAsync(stream, packageManifest, CookJson.Default.PackageManifest, cancellationToken).ConfigureAwait(false);
            }

            byte[] stagedManifestBytes = await File.ReadAllBytesAsync(stagedManifest, cancellationToken).ConfigureAwait(false);
            if (File.Exists(pakPath) && File.Exists(manifestPath) &&
                HashFile(pakPath) == pakHash &&
                File.ReadAllBytes(manifestPath).SequenceEqual(stagedManifestBytes))
            {
                CleanPackageDirectory(packageDirectory);
                return;
            }

            Directory.CreateDirectory(packageDirectory);
            File.Move(stagedPak, pakPath, overwrite: true);
            File.Move(stagedManifest, manifestPath, overwrite: true);
            CleanPackageDirectory(packageDirectory);
        }
        finally
        {
            if (File.Exists(stagedPak))
            {
                File.Delete(stagedPak);
            }

            if (File.Exists(stagedManifest))
            {
                File.Delete(stagedManifest);
            }
        }
    }

    private static CookManifest? ReadCookManifest(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        using FileStream stream = File.OpenRead(path);
        CookManifest? manifest = JsonSerializer.Deserialize(stream, CookJson.Default.CookManifest);
        if (manifest is not { AibouCookVersion: 1, Assets: not null })
        {
            throw new InvalidDataException($"'{path}' is not an Aibou v1 cook manifest.");
        }

        return manifest;
    }

    private static async Task WriteJsonAtomicallyAsync<T>(string path, T value, JsonTypeInfo<T> typeInfo, CancellationToken cancellationToken)
    {
        string tempPath = path + "." + Path.GetRandomFileName();
        try
        {
            await using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 16 * 1024, useAsync: true))
            {
                await JsonSerializer.SerializeAsync(stream, value, typeInfo, cancellationToken).ConfigureAwait(false);
            }

            File.Move(tempPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    private static string GetObjectPathFromHash(string output, string hash) =>
        Path.Combine(output, "objects", hash + ".object");

    private static void CleanPackageDirectory(string packageDirectory)
    {
        foreach (string file in Directory.EnumerateFiles(packageDirectory))
        {
            string name = Path.GetFileName(file);
            if (name is not ("content.pak" or "manifest.json"))
            {
                File.Delete(file);
            }
        }

        foreach (string directory in Directory.EnumerateDirectories(packageDirectory))
        {
            FileAttributes attributes = File.GetAttributes(directory);
            Directory.Delete(directory, recursive: (attributes & FileAttributes.ReparsePoint) == 0);
        }
    }

    private static string HashBytes(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static string HashFile(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static StringComparer PathComparer => StringComparer.OrdinalIgnoreCase;
}
