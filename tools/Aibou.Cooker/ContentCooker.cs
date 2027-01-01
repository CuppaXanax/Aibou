using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Aibou.Content.Cooking;
using Aibou.Content.Compression;
using Aibou.Content.Importers;
using Aibou.Content.Pak;
using Aibou.Core.Diagnostics;
using Aibou.Levels;
using Aibou.Levels.Prefabs;
using Aibou.Levels.Streaming;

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
    int AlignmentBytes,
    CookDependency[] Dependencies,
    SkinInfluenceReductionDiagnostic[]? SkinningDiagnostics = null);
internal sealed record CookManifest(int AibouCookVersion, string Target, string Configuration, CookAsset[] Assets);
internal sealed record CookSkinningDiagnostic(string SourcePath, SkinInfluenceReductionDiagnostic Diagnostic);
internal sealed record CookBuildResult(
    int Cooked,
    int Reused,
    IReadOnlyList<CookSkinningDiagnostic> SkinningDiagnostics);

[JsonSerializable(typeof(CookManifest))]
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal partial class CookJson : JsonSerializerContext;

internal sealed record CookDiagnostic(string SourcePath, int Code, string Message, int Line = 0, int Column = 0);

internal sealed class AssetCookException(
    string sourcePath,
    string message,
    Exception? inner = null,
    int code = 1004,
    int line = 0,
    int column = 0)
    : IOException($"Cannot cook '{sourcePath}': {message}", inner)
{
    public string SourcePath { get; } = sourcePath;
    public CookDiagnostic Diagnostic { get; } = new(sourcePath, code, message, line, column);
}

internal sealed class AssetCookDiagnosticsException(IReadOnlyList<CookDiagnostic> diagnostics)
    : IOException(string.Join(
        Environment.NewLine,
        diagnostics.Select(static diagnostic =>
        {
            string location = diagnostic.Line > 0 && diagnostic.Column > 0
                ? $"({diagnostic.Line},{diagnostic.Column})"
                : string.Empty;
            return $"{diagnostic.SourcePath}{location}: error AIBOU{diagnostic.Code:D4}: {diagnostic.Message}";
        })))
{
    public IReadOnlyList<CookDiagnostic> Diagnostics { get; } = diagnostics;
}

public static class ContentCooker
{
    private const int Version = 1;
    private const string SharedPackageKey = "shared";
    private const string SharedPackageFileName = "shared.pak";
    private const string LevelPackageKeyPrefix = "level:";
    private const string LevelPackageDirectory = "levels";
    private const string WebBundleDirectory = "bundles";
    private const string PackageFileExtension = ".pak";
    private sealed class SourceAsset(
        string sourcePath,
        string fullPath,
        string cookedPath,
        IAssetCooker cooker,
        byte[] sourceBytes,
        string sourceSha256,
        bool isSynthetic = false)
    {
        public string SourcePath { get; } = sourcePath;
        public string FullPath { get; } = fullPath;
        public string CookedPath { get; } = cookedPath;
        public IAssetCooker Cooker { get; } = cooker;
        public byte[] SourceBytes { get; } = sourceBytes;
        public string SourceSha256 { get; } = sourceSha256;
        public bool IsSynthetic { get; } = isSynthetic;
        public AssetCookDependency[] RawDependencies { get; set; } = [];
        public ResolvedDependency[] Dependencies { get; set; } = [];
        public string ObjectSha256 { get; set; } = string.Empty;
        public string CacheKey { get; set; } = string.Empty;
        public byte[] CookedBytes { get; set; } = [];
        public int AlignmentBytes { get; set; } = 16;
        public bool Reused { get; set; }
        public SkinInfluenceReductionDiagnostic[] SkinningDiagnostics { get; set; } = [];
    }

    private sealed record ResolvedDependency(string Path, string ResolvedPath, SourceAsset Asset, int Line, int Column);

    internal static void VerifyPackageOutput(string packageDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packageDirectory);
        string root = Path.GetFullPath(packageDirectory);
        string manifestPath = Path.Combine(root, "manifest.json");
        if (!File.Exists(manifestPath))
        {
            throw new FileNotFoundException($"Required cooked package manifest '{manifestPath}' was not found.", manifestPath);
        }

        PakContentManifest manifest = PakContentManifest.Deserialize(File.ReadAllBytes(manifestPath));
        if (!manifest.Assets.Any(static asset => string.Equals(asset.Path, "Shaders/shaders.bin", StringComparison.Ordinal)))
        {
            throw new InvalidDataException("Cooked package manifest does not contain the required Shaders/shaders.bin asset.");
        }

        foreach (PakContentPackage package in manifest.Packages)
        {
            string path = Path.Combine(root, package.FileName.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"Required cooked package file '{package.FileName}' is missing.", path);
            }
            if (!HashFile(path).Equals(package.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Cooked package file '{package.FileName}' does not match its manifest SHA-256.");
            }
            if (manifest.Target == "web" && (!File.Exists(path + ".br") || !File.Exists(path + ".gz")))
            {
                throw new FileNotFoundException(
                    $"Cooked web package file '{package.FileName}' is missing its Brotli or gzip variant.",
                    !File.Exists(path + ".br") ? path + ".br" : path + ".gz");
            }
        }
    }

    public static async Task<(int Cooked, int Reused)> BuildAsync(
        string source,
        string output,
        string target,
        string configuration = "Release",
        CancellationToken cancellationToken = default,
        string? dxcPath = null)
    {
        CookBuildResult result = await BuildWithDiagnosticsAsync(
            source,
            output,
            target,
            configuration,
            cancellationToken,
            dxcPath).ConfigureAwait(false);
        return (result.Cooked, result.Reused);
    }

    /// <summary>Builds content using the supplied cooker registry.</summary>
    public static async Task<(int Cooked, int Reused)> BuildAsync(
        string source,
        string output,
        string target,
        AssetCookingPipeline pipeline,
        string configuration = "Release",
        CancellationToken cancellationToken = default)
    {
        CookBuildResult result = await BuildWithDiagnosticsAsync(
            source,
            output,
            target,
            pipeline,
            configuration,
            cancellationToken).ConfigureAwait(false);
        return (result.Cooked, result.Reused);
    }

    internal static Task<CookBuildResult> BuildWithDiagnosticsAsync(
        string source,
        string output,
        string target,
        string configuration = "Release",
        CancellationToken cancellationToken = default,
        string? dxcPath = null,
        GltfSkinningOptions? skinning = null,
        IEnumerable<string>? shaderAssemblies = null,
        IEnumerable<string>? graphicsBackends = null,
        int? jobCount = null)
    {
        var jobs = new CookJobs(jobCount ?? Environment.ProcessorCount);
        var pipeline = CreatePipeline(dxcPath, skinning, shaderAssemblies, graphicsBackends, jobs);
        foreach (var model in CharacterCooker.Discover(shaderAssemblies ?? [], output, jobs))
        {
            pipeline.Register(model);
        }
        return BuildWithDiagnosticsAsync(
            source,
            output,
            target,
            pipeline,
            configuration,
            cancellationToken,
            jobs);
    }

    internal static async Task<CookBuildResult> BuildWithDiagnosticsAsync(
        string source,
        string output,
        string target,
        AssetCookingPipeline pipeline,
        string configuration = "Release",
        CancellationToken cancellationToken = default,
        CookJobs? jobs = null)
    {
        Activity? activity = EngineDiagnostics.ActivitySource.HasListeners()
            ? EngineDiagnostics.ActivitySource.StartActivity("Aibou.ContentCook")
            : null;
        try
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(source);
            ArgumentException.ThrowIfNullOrWhiteSpace(output);
            ArgumentNullException.ThrowIfNull(pipeline);
            if (target is not ("windows" or "linux" or "web"))
            {
                throw new ArgumentOutOfRangeException(nameof(target), target, "Target must be windows, linux, or web.");
            }

            if (configuration is not ("Debug" or "Release"))
            {
                throw new ArgumentOutOfRangeException(nameof(configuration), configuration, "Configuration must be Debug or Release.");
            }

            var effectivePipeline = new AssetCookingPipeline();
            foreach (IAssetCooker cooker in pipeline.Cookers)
            {
                effectivePipeline.Register(cooker);
            }

            if (effectivePipeline.FindCooker("aibou-streaming-manifest" + LevelStreamingManifest.ManifestExtension) is null)
            {
                effectivePipeline.Register(new LevelStreamingManifestCooker());
            }

            activity?.SetTag("aibou.cooker.source", Path.GetFullPath(source));
            activity?.SetTag("aibou.cooker.output", Path.GetFullPath(output));
            activity?.SetTag("aibou.cooker.target", target);
            CookBuildResult result = await BuildCoreAsync(source, output, target, configuration, effectivePipeline, jobs ?? CookJobs.Serial, cancellationToken).ConfigureAwait(false);
            activity?.SetTag("aibou.cooker.assets_cooked", result.Cooked);
            activity?.SetTag("aibou.cooker.assets_reused", result.Reused);
            return result;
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

    private static async Task<CookBuildResult> BuildCoreAsync(
        string source,
        string output,
        string target,
        string configuration,
        AssetCookingPipeline pipeline,
        CookJobs jobs,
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
        SourceAsset[] discovered = DiscoverAssets(source, pipeline);
        SourceAsset[] assets = [.. discovered, .. CreateSyntheticAssets(source, discovered, pipeline)];
        Array.Sort(assets, static (left, right) => StringComparer.Ordinal.Compare(left.SourcePath, right.SourcePath));
        var sourceMap = assets.ToDictionary(static asset => asset.SourcePath, PathComparer);
        var cookedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var diagnostics = new List<CookDiagnostic>();
        foreach (SourceAsset asset in assets)
        {
            if (asset.CookedPath.Contains('\\') || !cookedPaths.Add(asset.CookedPath))
            {
                diagnostics.Add(new CookDiagnostic(asset.SourcePath, 1004, $"Invalid or duplicate cooked path '{asset.CookedPath}'."));
                continue;
            }

            try
            {
                IEnumerable<AssetCookDependency> dependencies = asset.Cooker.GetDependencies(asset.SourceBytes);
                if (asset.Cooker is IAssetCookerAggregateInputs aggregateCooker)
                {
                    dependencies = dependencies.Concat(assets
                        .Where(candidate => aggregateCooker.AggregateAssetTypes.Contains(candidate.Cooker.AssetType, StringComparer.Ordinal))
                        .Select(candidate => new AssetCookDependency(
                            Path.GetRelativePath(Path.GetDirectoryName(asset.FullPath)!, candidate.FullPath).Replace('\\', '/'),
                            candidate.Cooker.AssetType)));
                }

                asset.RawDependencies = LocateDependencySources(asset.SourceBytes, dependencies.ToArray())
                    .OrderBy(static dependency => dependency.Path, StringComparer.Ordinal)
                    .ThenBy(static dependency => dependency.Line)
                    .ThenBy(static dependency => dependency.Column)
                    .ToArray();
                var resolved = new List<ResolvedDependency>(asset.RawDependencies.Length);
                foreach (AssetCookDependency dependency in asset.RawDependencies)
                {
                    ResolvedDependency? item = ResolveDependency(source, asset, dependency, pipeline, sourceMap, diagnostics);
                    if (item is not null)
                    {
                        resolved.Add(item);
                    }
                }

                // Each occurrence is validated for diagnostics; the graph records each resolved asset once.
                asset.Dependencies = [.. resolved.DistinctBy(static item => item.ResolvedPath, StringComparer.Ordinal)];
            }
            catch (Exception exception)
            {
                diagnostics.Add(CreateSourceDiagnostic(asset.SourcePath, exception));
            }
        }

        diagnostics.AddRange(FindCycles(assets));
        if (diagnostics.Count != 0)
        {
            throw new AssetCookDiagnosticsException(diagnostics);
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
            await CookAssetsAsync(
                assets,
                asset => CookAssetAsync(asset, source, output, target, configuration, pipeline, oldAssets, stagingDirectory, cancellationToken),
                jobs,
                cancellationToken).ConfigureAwait(false);
            foreach (SourceAsset asset in assets)
            {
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
                    asset.AlignmentBytes,
                    dependencies,
                    asset.SkinningDiagnostics));
            }

            await WritePackageAsync(output, target, assets, cancellationToken).ConfigureAwait(false);
            var cookManifest = new CookManifest(Version, target, configuration, [.. manifestAssets]);
            await WriteJsonAtomicallyAsync(cookManifestPath, cookManifest, CookJson.Default.CookManifest, cancellationToken).ConfigureAwait(false);
            PruneObjects(objectDirectory, manifestAssets);
        }
        finally
        {
            if (Directory.Exists(stagingDirectory))
            {
                Directory.Delete(stagingDirectory, recursive: true);
            }
        }

        CookSkinningDiagnostic[] skinningDiagnostics = assets
            .OrderBy(static asset => asset.SourcePath, StringComparer.Ordinal)
            .SelectMany(static asset => asset.SkinningDiagnostics.Select(diagnostic =>
                new CookSkinningDiagnostic(asset.SourcePath, diagnostic)))
            .ToArray();
        return new CookBuildResult(assets.Length - reused, reused, skinningDiagnostics);
    }

    private static AssetCookingPipeline CreatePipeline(
        string? dxcPath,
        GltfSkinningOptions? skinning,
        IEnumerable<string>? shaderAssemblies,
        IEnumerable<string>? graphicsBackends,
        CookJobs jobs) =>
        new AssetCookingPipeline()
            .Register(new LevelCooker())
            .Register(new LevelStreamingManifestCooker())
            .Register(new PrefabCooker())
            .Register(new MaterialCooker())
            .Register(new ShaderGraphAssetCooker())
            .Register(new ShaderArchiveCooker(dxcPath, shaderAssemblies, graphicsBackends, jobs: jobs))
            .Register(new ValidatedPassthroughCooker(
                "BakedGiCooker",
                "baked-gi",
                ".aiblm",
                ".aibpv"))
            .Register(new ValidatedPassthroughCooker(
                "ShaderSourceCooker",
                "shader-source",
                ".hlsl",
                ".hlsli",
                ".wgsl",
                ".wgsli"))
            .Register(new TextureCooker(jobs))
            .Register(new ModelCooker(skinning ?? new GltfSkinningOptions(), jobs))
            .Register(new AudioCooker());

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

    private static SourceAsset[] CreateSyntheticAssets(
        string source,
        IReadOnlyList<SourceAsset> discovered,
        AssetCookingPipeline pipeline)
    {
        List<SourceAsset> synthetic = [];
        foreach (IAssetCookerSyntheticSource provider in pipeline.Cookers.OfType<IAssetCookerSyntheticSource>())
        {
            IAssetCooker cooker = (IAssetCooker)provider;
            if (discovered.Any(asset => ReferenceEquals(asset.Cooker, cooker)))
            {
                continue;
            }

            string path = provider.SyntheticSourcePath;
            byte[] bytes = provider.SyntheticSourceBytes.ToArray();
            synthetic.Add(new SourceAsset(
                path,
                Path.Combine(source, path),
                cooker.GetCookedRelativePath(path).Replace('\\', '/'),
                cooker,
                bytes,
                HashBytes(bytes),
                isSynthetic: true));
        }
        return [.. synthetic];
    }

    private static AssetCookAggregateInput[] GetAggregateInputs(SourceAsset asset)
    {
        if (asset.Cooker is not IAssetCookerAggregateInputs aggregateCooker)
        {
            return [];
        }

        return asset.Dependencies
            .Where(dependency => aggregateCooker.AggregateAssetTypes.Contains(
                dependency.Asset.Cooker.AssetType,
                StringComparer.Ordinal))
            .Select(static dependency => new AssetCookAggregateInput(
                dependency.Path,
                dependency.ResolvedPath,
                dependency.Asset.Cooker.AssetType,
                dependency.Asset.SourceBytes,
                dependency.Asset.CookedBytes))
            .ToArray();
    }

    private static bool IsSynthetic(SourceAsset asset) =>
        asset.IsSynthetic;

    private static ResolvedDependency? ResolveDependency(
        string sourceRoot,
        SourceAsset referencingAsset,
        AssetCookDependency dependency,
        AssetCookingPipeline pipeline,
        IReadOnlyDictionary<string, SourceAsset> assets,
        List<CookDiagnostic> diagnostics)
    {
        if (string.IsNullOrWhiteSpace(dependency.Path) ||
            Path.IsPathRooted(dependency.Path) ||
            (dependency.Path.Length > 1 && char.IsLetter(dependency.Path[0]) && dependency.Path[1] == ':'))
        {
            diagnostics.Add(new CookDiagnostic(
                referencingAsset.SourcePath, 1004,
                $"Reference '{dependency.Path}' must be a relative asset path.",
                dependency.Line, dependency.Column));
            return null;
        }

        bool rootRelative = dependency.ExpectedAssetType == "level";
        string dependencyPath = dependency.Path;
        if (rootRelative)
        {
            try
            {
                dependencyPath = NormalizeLevelUri(dependencyPath);
            }
            catch (InvalidDataException exception)
            {
                diagnostics.Add(new CookDiagnostic(
                    referencingAsset.SourcePath, 1004, exception.Message,
                    dependency.Line, dependency.Column));
                return null;
            }
        }

        string candidate;
        try
        {
            string relative = dependencyPath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
            candidate = Path.GetFullPath(Path.Combine(
                sourceRoot,
                rootRelative
                    ? string.Empty
                    : Path.GetDirectoryName(referencingAsset.SourcePath.Replace('/', Path.DirectorySeparatorChar)) ?? string.Empty,
                relative));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            diagnostics.Add(new CookDiagnostic(
                referencingAsset.SourcePath, 1004,
                $"Reference '{dependency.Path}' is not a valid asset path: {exception.Message}",
                dependency.Line, dependency.Column));
            return null;
        }

        string rootPrefix = Path.EndsInDirectorySeparator(sourceRoot) ? sourceRoot : sourceRoot + Path.DirectorySeparatorChar;
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!candidate.StartsWith(rootPrefix, comparison))
        {
            diagnostics.Add(new CookDiagnostic(
                referencingAsset.SourcePath, 1004,
                $"Reference '{dependency.Path}' escapes the content source directory.",
                dependency.Line, dependency.Column));
            return null;
        }

        string candidateRelative = Path.GetRelativePath(sourceRoot, candidate).Replace('\\', '/');
        var candidates = new List<string> { candidateRelative };
        if (dependency.ExpectedAssetType == "level" &&
            candidateRelative.EndsWith(LevelCooker.CookedExtension, StringComparison.OrdinalIgnoreCase))
        {
            candidates.Add(candidateRelative + ".json");
        }

        if (dependency.ExpectedAssetType == "prefab" &&
            candidateRelative.EndsWith(PrefabCooker.CookedExtension, StringComparison.OrdinalIgnoreCase))
        {
            candidates.Add(candidateRelative + ".json");
        }

        string? wrongPath = null;
        string? wrongKind = null;
        string? noCookerPath = null;
        foreach (string candidatePath in candidates.Distinct(PathComparer))
        {
            if (assets.TryGetValue(candidatePath, out SourceAsset? resolved))
            {
                if (string.Equals(resolved.Cooker.AssetType, dependency.ExpectedAssetType, StringComparison.Ordinal))
                {
                    return new ResolvedDependency(dependency.Path, resolved.SourcePath, resolved, dependency.Line, dependency.Column);
                }

                wrongPath ??= candidatePath;
                wrongKind ??= resolved.Cooker.AssetType;
                continue;
            }

            string fullCandidate = Path.Combine(sourceRoot, candidatePath.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(fullCandidate))
            {
                IAssetCooker? actual = pipeline.FindCooker(candidatePath);
                if (actual is null)
                {
                    noCookerPath ??= candidatePath;
                }
                else if (string.Equals(actual.AssetType, dependency.ExpectedAssetType, StringComparison.Ordinal))
                {
                    noCookerPath ??= candidatePath;
                }
                else
                {
                    wrongPath ??= candidatePath;
                    wrongKind ??= actual.AssetType;
                }
            }
        }

        int code;
        string message;
        if (wrongPath is not null)
        {
            code = 1002;
            message = $"Reference '{dependency.Path}' expects {dependency.ExpectedAssetType}, but '{wrongPath}' is {wrongKind}.";
        }
        else if (noCookerPath is not null)
        {
            code = 1005;
            message = $"No cooker is registered for referenced asset '{noCookerPath}'.";
        }
        else
        {
            code = 1001;
            message = $"Missing {dependency.ExpectedAssetType} reference '{dependency.Path}'.";
        }

        diagnostics.Add(new CookDiagnostic(referencingAsset.SourcePath, code, message, dependency.Line, dependency.Column));
        return null;
    }

    private static AssetCookDependency[] LocateDependencySources(
        ReadOnlySpan<byte> source,
        IReadOnlyList<AssetCookDependency> dependencies)
    {
        if (dependencies.Count == 0 || !LooksLikeJson(source))
        {
            return dependencies.ToArray();
        }

        var result = new List<AssetCookDependency>(dependencies.Count);
        var wanted = dependencies
            .Select(static dependency => (dependency.Path, dependency.ExpectedAssetType))
            .ToHashSet();
        var offsets = new Dictionary<(string Path, string AssetType), List<(int Line, int Column)>>();
        var reader = new Utf8JsonReader(source);
        string? propertyName = null;
        int textureObjectDepth = -1;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.PropertyName)
            {
                propertyName = reader.GetString();
                continue;
            }

            if (reader.TokenType == JsonTokenType.StartObject)
            {
                if (string.Equals(propertyName, "textures", StringComparison.OrdinalIgnoreCase))
                {
                    textureObjectDepth = reader.CurrentDepth;
                }

                propertyName = null;
                continue;
            }

            if (reader.TokenType == JsonTokenType.EndObject)
            {
                if (reader.CurrentDepth == textureObjectDepth)
                {
                    textureObjectDepth = -1;
                }

                propertyName = null;
                continue;
            }

            if (reader.TokenType != JsonTokenType.String)
            {
                propertyName = null;
                continue;
            }

            string? value = reader.GetString();
            string? expectedType =
                textureObjectDepth >= 0 ? "texture" :
                string.Equals(propertyName, "model", StringComparison.OrdinalIgnoreCase) ? "model" :
                string.Equals(propertyName, "basePrefabUri", StringComparison.OrdinalIgnoreCase) ? "prefab" :
                string.Equals(propertyName, "levelUri", StringComparison.OrdinalIgnoreCase) ? "level" :
                null;
            propertyName = null;
            if (value is null || expectedType is null || !wanted.Contains((value, expectedType)))
            {
                continue;
            }

            (int line, int column) = GetLineAndColumn(source, reader.TokenStartIndex);
            var key = (value, expectedType);
            if (!offsets.TryGetValue(key, out List<(int Line, int Column)>? locations))
            {
                locations = [];
                offsets.Add(key, locations);
            }

            locations.Add((line, column));
        }

        var used = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (AssetCookDependency dependency in dependencies)
        {
            var key = (dependency.Path, dependency.ExpectedAssetType);
            if (dependency.Line > 0 ||
                !offsets.TryGetValue(key, out List<(int Line, int Column)>? locations))
            {
                result.Add(dependency);
                continue;
            }

            string useKey = dependency.ExpectedAssetType + "\0" + dependency.Path;
            used.TryGetValue(useKey, out int index);
            if (index >= locations.Count)
            {
                result.Add(dependency);
                continue;
            }

            used[useKey] = index + 1;
            (int line, int column) = locations[index];
            result.Add(dependency with { Line = line, Column = column });
        }

        return [.. result];
    }

    private static bool LooksLikeJson(ReadOnlySpan<byte> source)
    {
        foreach (byte value in source)
        {
            if (value is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
            {
                continue;
            }

            return value is (byte)'{' or (byte)'[';
        }

        return false;
    }

    private static (int Line, int Column) GetLineAndColumn(ReadOnlySpan<byte> source, long offset)
    {
        int line = 1;
        int column = 1;
        foreach (byte value in source[..(int)offset])
        {
            if (value == (byte)'\n')
            {
                line++;
                column = 1;
            }
            else
            {
                column++;
            }
        }

        return (line, column);
    }

    private static CookDiagnostic CreateSourceDiagnostic(string sourcePath, Exception exception)
    {
        Exception? current = exception;
        while (current is not null)
        {
            if (current is ShaderCookConfigurationException shaderException)
            {
                return new CookDiagnostic(
                    sourcePath,
                    1004,
                    shaderException.Message,
                    shaderException.Line,
                    shaderException.Column);
            }

            if (current is JsonException jsonException)
            {
                return new CookDiagnostic(
                    sourcePath,
                    1004,
                    jsonException.Message,
                    (int)(jsonException.LineNumber.GetValueOrDefault(-1) + 1),
                    (int)(jsonException.BytePositionInLine.GetValueOrDefault(-1) + 1));
            }

            current = current.InnerException;
        }

        return new CookDiagnostic(sourcePath, 1004, exception.Message);
    }

    private static CookDiagnostic[] FindCycles(SourceAsset[] assets)
    {
        var diagnostics = new List<CookDiagnostic>();
        var states = new Dictionary<string, byte>(PathComparer);
        var stack = new List<SourceAsset>();
        var reported = new HashSet<string>(StringComparer.Ordinal);

        foreach (SourceAsset asset in assets)
        {
            Visit(asset);
        }

        return [.. diagnostics];

        void Visit(SourceAsset asset)
        {
            if (states.TryGetValue(asset.SourcePath, out byte state))
            {
                if (state != 0)
                {
                    return;
                }
            }

            states[asset.SourcePath] = 1;
            stack.Add(asset);
            foreach (ResolvedDependency dependency in asset.Dependencies.OrderBy(static item => item.ResolvedPath, StringComparer.Ordinal))
            {
                if (!states.TryGetValue(dependency.Asset.SourcePath, out byte dependencyState))
                {
                    Visit(dependency.Asset);
                }
                else if (dependencyState == 1)
                {
                    int start = stack.FindIndex(item => PathComparer.Equals(item.SourcePath, dependency.Asset.SourcePath));
                    string[] cycle = stack.Skip(start).Select(static item => item.SourcePath).Append(dependency.Asset.SourcePath).ToArray();
                    string key = string.Join("\0", cycle);
                    if (reported.Add(key))
                    {
                        diagnostics.Add(new CookDiagnostic(
                            asset.SourcePath,
                            1003,
                            $"Asset dependency cycle detected: {string.Join(" -> ", cycle)}.",
                            dependency.Line,
                            dependency.Column));
                    }
                }
            }

            stack.RemoveAt(stack.Count - 1);
            states[asset.SourcePath] = 2;
        }
    }

    /// <summary>Cooks every asset after its dependencies, and throws the failure a one-at-a-time cook would have met first.</summary>
    private static async Task CookAssetsAsync(
        SourceAsset[] assets,
        Func<SourceAsset, Task> cookAsync,
        CookJobs jobs,
        CancellationToken cancellationToken)
    {
        List<SourceAsset> order = OrderByDependencies(assets);
        if (jobs.Count == 1)
        {
            foreach (SourceAsset asset in order)
            {
                await cookAsync(asset).ConfigureAwait(false);
            }

            return;
        }

        var gate = new Lock();
        int failedIndex = int.MaxValue;
        ExceptionDispatchInfo? failure = null;
        var tasks = new Dictionary<SourceAsset, Task<bool>>(order.Count, ReferenceEqualityComparer.Instance);
        for (int i = 0; i < order.Count; i++)
        {
            SourceAsset asset = order[i];
            tasks.Add(asset, CookInTurnAsync(i, asset, [.. asset.Dependencies.Select(dependency => tasks[dependency.Asset])]));
        }

        await Task.WhenAll(tasks.Values).ConfigureAwait(false);
        failure?.Throw();

        async Task<bool> CookInTurnAsync(int index, SourceAsset asset, Task<bool>[] dependencies)
        {
            if ((await Task.WhenAll(dependencies).ConfigureAwait(false)).Contains(false))
            {
                return false;
            }

            try
            {
                bool cooked = false;
                await jobs.RunAsync(
                    async () =>
                    {
                        // Earlier assets still run, because one of them may hold the failure to report.
                        if (index < Volatile.Read(ref failedIndex))
                        {
                            await cookAsync(asset).ConfigureAwait(false);
                            cooked = true;
                        }
                    },
                    cancellationToken).ConfigureAwait(false);
                return cooked;
            }
            catch (Exception exception)
            {
                lock (gate)
                {
                    if (index < failedIndex)
                    {
                        Volatile.Write(ref failedIndex, index);
                        failure = ExceptionDispatchInfo.Capture(exception);
                    }
                }

                return false;
            }
        }
    }

    private static List<SourceAsset> OrderByDependencies(SourceAsset[] assets)
    {
        var order = new List<SourceAsset>(assets.Length);
        var visited = new HashSet<SourceAsset>(ReferenceEqualityComparer.Instance);
        foreach (SourceAsset asset in assets)
        {
            Visit(asset);
        }

        return order;

        void Visit(SourceAsset asset)
        {
            if (!visited.Add(asset))
            {
                return;
            }

            foreach (ResolvedDependency dependency in asset.Dependencies.OrderBy(static item => item.ResolvedPath, StringComparer.Ordinal))
            {
                Visit(dependency.Asset);
            }

            order.Add(asset);
        }
    }

    private static async Task CookAssetAsync(
        SourceAsset asset,
        string sourceRoot,
        string output,
        string target,
        string configuration,
        AssetCookingPipeline pipeline,
        IReadOnlyDictionary<string, CookAsset> oldAssets,
        string stagingDirectory,
        CancellationToken cancellationToken)
    {
        using Activity? activity = EngineDiagnostics.ActivitySource.HasListeners()
            ? EngineDiagnostics.ActivitySource.StartActivity("Aibou.ContentCook.Asset")
            : null;
        activity?.SetTag("aibou.cooker.source", asset.SourcePath);
        activity?.SetTag("aibou.cooker.output", asset.CookedPath);
        activity?.SetTag("aibou.cooker.name", asset.Cooker.Name);
        activity?.SetTag("aibou.cooker.source_bytes", asset.SourceBytes.LongLength);
        asset.CacheKey = CreateCacheKey(asset, target, configuration);
        if (oldAssets.TryGetValue(asset.SourcePath, out CookAsset? previous) &&
            previous.CacheKey == asset.CacheKey &&
            previous.Cooker == asset.Cooker.Name &&
            previous.CookerVersion == asset.Cooker.Version &&
            previous.Target == target &&
            IsValidAlignment(previous.AlignmentBytes))
        {
            string cachedObjectPath = GetObjectPathFromHash(output, previous.ObjectSha256);
            if (File.Exists(cachedObjectPath) && HashFile(cachedObjectPath) == previous.ObjectSha256)
            {
                asset.CookedBytes = await File.ReadAllBytesAsync(cachedObjectPath, cancellationToken).ConfigureAwait(false);
                asset.ObjectSha256 = previous.ObjectSha256;
                asset.AlignmentBytes = previous.AlignmentBytes;
                asset.SkinningDiagnostics = previous.SkinningDiagnostics ?? [];
                asset.Reused = true;
                activity?.SetTag("aibou.cooker.cache_hit", true);
                activity?.SetTag("aibou.cooker.cooked_bytes", asset.CookedBytes.LongLength);
                ThrowIfSourceChanged(asset);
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
                aggregateInputs: GetAggregateInputs(asset),
                cancellationToken: cancellationToken).ConfigureAwait(false);
            ValidateAlignment(asset.SourcePath, result.AlignmentBytes);
            asset.AlignmentBytes = result.AlignmentBytes;
            asset.SkinningDiagnostics = result.SkinningDiagnostics?.ToArray() ?? [];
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
        catch (Exception exception) when (exception is not (AssetCookException or OperationCanceledException))
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
            CookDiagnostic diagnostic = CreateSourceDiagnostic(asset.SourcePath, exception);
            throw new AssetCookException(
                asset.SourcePath,
                diagnostic.Message,
                exception,
                diagnostic.Code,
                diagnostic.Line,
                diagnostic.Column);
        }

        ThrowIfSourceChanged(asset);
    }

    private static void ThrowIfSourceChanged(SourceAsset asset)
    {
        if (!IsSynthetic(asset) && HashFile(asset.FullPath) != asset.SourceSha256)
        {
            throw new AssetCookException(asset.SourcePath, "Source changed while cooking; retry the cook.");
        }
    }

    private static string CreateCacheKey(SourceAsset asset, string target, string configuration)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(hash, asset.SourceSha256);
        Append(hash, asset.Cooker.Name);
        Append(hash, asset.Cooker.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (asset.Cooker is ModelCooker { SkinningOptions: { } options } &&
            (asset.SourcePath.EndsWith(".glb", StringComparison.OrdinalIgnoreCase) ||
             asset.SourcePath.EndsWith(".vrm", StringComparison.OrdinalIgnoreCase)))
        {
            Append(hash, options.MaximumInfluences.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Append(hash, options.ReductionPolicy.ToString());
        }
        Append(hash, asset.CookedPath);
        Append(hash, target);
        Append(hash, configuration);
        foreach (ResolvedDependency dependency in asset.Dependencies.OrderBy(static item => item.ResolvedPath, StringComparer.Ordinal))
        {
            Append(hash, dependency.ResolvedPath);
            Append(hash, dependency.Asset.ObjectSha256);
        }
        if (asset.Cooker is IAssetCookerToolIdentity toolIdentity)
        {
            Append(hash, toolIdentity.GetToolIdentity());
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

    private sealed record PackagePayload(string Path, byte[] Data, int Alignment);
    private sealed record PackageGroup(string Key, string? LevelUri, string FileName, PackagePayload[] Assets);

    private static async Task WritePackageAsync(
        string output,
        string target,
        SourceAsset[] assets,
        CancellationToken cancellationToken)
    {
        string packageDirectory = Path.Combine(output, "package");
        string manifestPath = Path.Combine(packageDirectory, "manifest.json");
        string stagingDirectory = Path.Combine(output, ".package-staging");
        string stagedManifest = Path.Combine(output, ".package-manifest.json.staged");
        if (Directory.Exists(packageDirectory) &&
            !File.Exists(manifestPath) &&
            (Directory.EnumerateFiles(packageDirectory).Any() || Directory.EnumerateDirectories(packageDirectory).Any()))
        {
            throw new IOException($"Refusing to overwrite unowned package content in '{packageDirectory}' without its manifest.");
        }

        try
        {
            if (Directory.Exists(stagingDirectory))
            {
                Directory.Delete(stagingDirectory, recursive: true);
            }

            Directory.CreateDirectory(stagingDirectory);
            PackageGroup[] groups = BuildPackageGroups(assets);
            var packageFiles = new Dictionary<string, PakContentPackage>(StringComparer.Ordinal);
            var assetFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var groupFiles = new Dictionary<string, string>(StringComparer.Ordinal);
            var reusedFiles = new HashSet<string>(StringComparer.Ordinal);
            foreach (PackageGroup group in groups)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string stagedPak = Path.Combine(stagingDirectory, group.FileName.Replace('/', Path.DirectorySeparatorChar));
                string? directory = Path.GetDirectoryName(stagedPak);
                if (directory is not null)
                {
                    Directory.CreateDirectory(directory);
                }

                await using (var stream = new FileStream(stagedPak, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true))
                {
                    PakCodecRegistry codecs = target == "web"
                        ? new PakCodecRegistry()
                        : PakCompressionCodecs.CreateRegistry();
                    AibouPakArchive.Create(
                        stream,
                        group.Assets
                            .OrderBy(static asset => asset.Path, StringComparer.Ordinal)
                            .Select(static asset => new PakArchivePayload(asset.Path, asset.Data, asset.Alignment)),
                        target == "web" ? PakCodec.None : PakCodec.Zstandard,
                        onlyWhenSmaller: true,
                        codecs: codecs);
                    await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                }

                string hash = HashFile(stagedPak);
                string fileName = target == "web"
                    ? $"{WebBundleDirectory}/{hash}{PackageFileExtension}"
                    : group.FileName;
                string finalStagedPak = Path.Combine(stagingDirectory, fileName.Replace('/', Path.DirectorySeparatorChar));
                if (!string.Equals(stagedPak, finalStagedPak, StringComparison.OrdinalIgnoreCase))
                {
                    string? finalDirectory = Path.GetDirectoryName(finalStagedPak);
                    if (finalDirectory is not null)
                    {
                        Directory.CreateDirectory(finalDirectory);
                    }

                    File.Move(stagedPak, finalStagedPak, overwrite: true);
                }

                // Web bundles are named by their contents, so one that is already there never needs compressing again.
                if (target == "web")
                {
                    if (PackageFilesMatch(packageDirectory, [new PakContentPackage(fileName, hash)], target))
                    {
                        reusedFiles.Add(fileName);
                    }
                    else
                    {
                        await WritePrecompressedVariantsAsync(finalStagedPak, cancellationToken).ConfigureAwait(false);
                    }
                }

                packageFiles[fileName] = new PakContentPackage(fileName, hash);
                groupFiles[group.Key] = fileName;
                foreach (PackagePayload asset in group.Assets)
                {
                    assetFiles.Add(asset.Path, fileName);
                }
            }

            var levelPackages = new List<PakContentLevel>();
            string? sharedFile = groupFiles.GetValueOrDefault(SharedPackageKey);
            foreach (PackageGroup group in groups.Where(static group => group.LevelUri is not null)
                         .OrderBy(static group => group.LevelUri, StringComparer.Ordinal))
            {
                var files = new List<string>(2);
                if (sharedFile is not null)
                {
                    files.Add(sharedFile);
                }

                files.Add(groupFiles[group.Key]);
                levelPackages.Add(new PakContentLevel(group.LevelUri!, [.. files]));
            }

            PakContentAsset[] manifestAssets = assetFiles
                .OrderBy(static item => item.Key, StringComparer.Ordinal)
                .Select(static item => new PakContentAsset(item.Key, item.Value))
                .ToArray();
            PakContentPackage[] manifestPackages = packageFiles.Values
                .OrderBy(static package => package.FileName, StringComparer.Ordinal)
                .ToArray();
            PakContentLevel[] manifestLevels = levelPackages
                .OrderBy(static level => level.LevelUri, StringComparer.Ordinal)
                .ToArray();
            var packageManifest = new PakContentManifest(Version, target, manifestPackages, manifestAssets, manifestLevels);
            await File.WriteAllBytesAsync(stagedManifest, PakContentManifest.Serialize(packageManifest), cancellationToken).ConfigureAwait(false);

            byte[] stagedManifestBytes = await File.ReadAllBytesAsync(stagedManifest, cancellationToken).ConfigureAwait(false);
            if (File.Exists(manifestPath) &&
                File.ReadAllBytes(manifestPath).SequenceEqual(stagedManifestBytes) &&
                PackageFilesMatch(packageDirectory, manifestPackages, target))
            {
                CleanPackageDirectory(packageDirectory, packageManifest);
                return;
            }

            Directory.CreateDirectory(packageDirectory);
            foreach (PakContentPackage package in manifestPackages)
            {
                if (reusedFiles.Contains(package.FileName))
                {
                    continue;
                }

                string stagedPath = Path.Combine(stagingDirectory, package.FileName.Replace('/', Path.DirectorySeparatorChar));
                string destination = Path.Combine(packageDirectory, package.FileName.Replace('/', Path.DirectorySeparatorChar));
                string? destinationDirectory = Path.GetDirectoryName(destination);
                if (destinationDirectory is not null)
                {
                    Directory.CreateDirectory(destinationDirectory);
                }

                File.Move(stagedPath, destination, overwrite: true);
                if (target == "web")
                {
                    File.Move(stagedPath + ".br", destination + ".br", overwrite: true);
                    File.Move(stagedPath + ".gz", destination + ".gz", overwrite: true);
                }
            }

            File.Move(stagedManifest, manifestPath, overwrite: true);
            CleanPackageDirectory(packageDirectory, packageManifest);
        }
        finally
        {
            if (Directory.Exists(stagingDirectory))
            {
                Directory.Delete(stagingDirectory, recursive: true);
            }

            if (File.Exists(stagedManifest))
            {
                File.Delete(stagedManifest);
            }
        }
    }

    private static PackageGroup[] BuildPackageGroups(SourceAsset[] assets)
    {
        Dictionary<string, SourceAsset> assetsByPath = assets.ToDictionary(static asset => asset.CookedPath, PathComparer);
        var owners = new Dictionary<string, HashSet<string>>(PathComparer);
        SourceAsset[] roots = assets
            .Where(static asset => asset.Cooker.AssetType == "streaming-manifest")
            .SelectMany(static asset => asset.Dependencies)
            .Where(static dependency => dependency.Asset.Cooker.AssetType == "level")
            .Select(static dependency => dependency.Asset)
            .DistinctBy(static asset => asset.CookedPath, PathComparer)
            .OrderBy(static asset => asset.CookedPath, StringComparer.Ordinal)
            .ToArray();
        string[] levels = roots.Select(static root => root.CookedPath).ToArray();
        foreach (SourceAsset root in roots)
        {
            string levelUri = root.CookedPath;
            var pending = new Stack<SourceAsset>();
            var visited = new HashSet<string>(PathComparer);
            pending.Push(root);
            while (pending.TryPop(out SourceAsset? asset))
            {
                if (!visited.Add(asset.CookedPath))
                {
                    continue;
                }

                if (!owners.TryGetValue(asset.CookedPath, out HashSet<string>? assetOwners))
                {
                    assetOwners = new HashSet<string>(StringComparer.Ordinal);
                    owners.Add(asset.CookedPath, assetOwners);
                }

                assetOwners.Add(levelUri);
                foreach (ResolvedDependency dependency in asset.Dependencies)
                {
                    pending.Push(dependency.Asset);
                }
            }
        }

        var shared = new List<SourceAsset>();
        var perLevel = levels.ToDictionary(static level => level, static _ => new List<SourceAsset>(), StringComparer.Ordinal);
        foreach (SourceAsset asset in assets)
        {
            if (!owners.TryGetValue(asset.CookedPath, out HashSet<string>? assetOwners) || assetOwners.Count != 1)
            {
                shared.Add(asset);
                continue;
            }

            string owner = assetOwners.Single();
            perLevel[owner].Add(asset);
        }

        var groups = new List<PackageGroup>();
        if (shared.Count != 0)
        {
            groups.Add(new PackageGroup(SharedPackageKey, null, SharedPackageFileName, [.. shared.Select(ToPackagePayload)]));
        }

        foreach ((string levelUri, List<SourceAsset> levelAssets) in perLevel.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            if (levelAssets.Count == 0)
            {
                continue;
            }

            string suffix = HashBytes(Encoding.UTF8.GetBytes(levelUri))[..16].ToLowerInvariant();
            groups.Add(new PackageGroup(
                LevelPackageKeyPrefix + levelUri,
                levelUri,
                $"{LevelPackageDirectory}/{suffix}{PackageFileExtension}",
                [.. levelAssets.Select(ToPackagePayload)]));
        }

        return [.. groups];
    }

    private static PackagePayload ToPackagePayload(SourceAsset asset) =>
        new(asset.CookedPath, asset.CookedBytes, asset.AlignmentBytes);

    private static string NormalizeLevelUri(string levelUri)
    {
        string normalized = levelUri.Trim();
        if (normalized.StartsWith("pak://", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized["pak://".Length..];
        }

        normalized = normalized.Replace('\\', '/').TrimStart('/');
        if (normalized.StartsWith("Content/", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized["Content/".Length..];
        }

        if (normalized.EndsWith(LevelCooker.AuthoringExtension, StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized[..^LevelCooker.AuthoringExtension.Length] + LevelCooker.CookedExtension;
        }

        if (normalized.Split('/').Any(static part => part is "" or "." or ".."))
        {
            throw new InvalidDataException($"Invalid level URI '{levelUri}' in streaming manifest.");
        }

        return normalized;
    }

    private static Task WritePrecompressedVariantsAsync(string pakPath, CancellationToken cancellationToken)
    {
        // The 16 MB window finds textures repeated across a bundle. It makes large bundles smaller than
        // CompressionLevel.SmallestSize does, which keeps a 4 MB window and is dozens of times slower.
        // 24 is the largest window browsers accept.
        var brotli = new BrotliCompressionOptions { Quality = 6, WindowLog2 = 24 };
        return Task.WhenAll(
            CompressAsync(".br", output => new BrotliStream(output, brotli, leaveOpen: true)),
            CompressAsync(".gz", static output => new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true)));

        Task CompressAsync(string extension, Func<Stream, Stream> createCompressor) => Task.Run(
            async () =>
            {
                await using FileStream input = File.OpenRead(pakPath);
                await using FileStream output = new(pakPath + extension, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true);
                await using Stream compressor = createCompressor(output);
                await input.CopyToAsync(compressor, 1024 * 1024, cancellationToken).ConfigureAwait(false);
            },
            cancellationToken);
    }

    private static bool PackageFilesMatch(string packageDirectory, IReadOnlyCollection<PakContentPackage> packages, string target)
    {
        foreach (PakContentPackage package in packages)
        {
            string path = Path.Combine(packageDirectory, package.FileName.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path) || !HashFile(path).Equals(package.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (target == "web" &&
                (!File.Exists(path + ".br") || !File.Exists(path + ".gz")))
            {
                return false;
            }
        }

        return true;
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

    private static void CleanPackageDirectory(string packageDirectory, PakContentManifest manifest)
    {
        var retainedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "manifest.json" };
        foreach (PakContentPackage package in manifest.Packages)
        {
            retainedFiles.Add(package.FileName);
            if (manifest.Target == "web")
            {
                retainedFiles.Add(package.FileName + ".br");
                retainedFiles.Add(package.FileName + ".gz");
            }
        }

        var directories = new List<string>();
        var pending = new Stack<string>();
        pending.Push(packageDirectory);
        while (pending.TryPop(out string? current))
        {
            foreach (string file in Directory.EnumerateFiles(current))
            {
                string relative = Path.GetRelativePath(packageDirectory, file).Replace('\\', '/');
                if (!retainedFiles.Contains(relative))
                {
                    File.Delete(file);
                }
            }

            foreach (string directory in Directory.EnumerateDirectories(current))
            {
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                {
                    Directory.Delete(directory, recursive: false);
                    continue;
                }

                directories.Add(directory);
                pending.Push(directory);
            }
        }

        for (int i = directories.Count - 1; i >= 0; i--)
        {
            if (!Directory.EnumerateFileSystemEntries(directories[i]).Any())
            {
                Directory.Delete(directories[i]);
            }
        }
    }

    private static void PruneObjects(string objectDirectory, IReadOnlyCollection<CookAsset> assets)
    {
        var referenced = assets.Select(static asset => asset.ObjectSha256 + ".object")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string objectPath in Directory.EnumerateFiles(objectDirectory, "*.object", SearchOption.TopDirectoryOnly))
        {
            if (!referenced.Contains(Path.GetFileName(objectPath)))
            {
                File.Delete(objectPath);
            }
        }
    }

    private static string HashBytes(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static bool IsValidAlignment(int alignment) =>
        alignment > 0 && alignment <= (1 << 30) && (alignment & (alignment - 1)) == 0;

    private static void ValidateAlignment(string sourcePath, int alignment)
    {
        if (!IsValidAlignment(alignment))
        {
            throw new AssetCookException(
                sourcePath,
                $"Cooker returned invalid pak alignment {alignment}; use a power of two between 1 and 2^30 bytes.");
        }
    }

    private static string HashFile(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static StringComparer PathComparer => StringComparer.OrdinalIgnoreCase;
}
