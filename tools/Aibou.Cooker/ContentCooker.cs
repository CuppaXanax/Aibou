using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aibou.Content.Cooking;
using Aibou.Content.Pak;
using Aibou.Core.Diagnostics;
using Aibou.Levels;
using Aibou.Levels.Prefabs;

namespace Aibou.Cooker;

internal sealed record Asset(string SourcePath, string Path, string SourceSha256, long SourceBytes, long CookedBytes, string[] Dependencies);
internal sealed record Manifest(int AibouCookVersion, string PakSha256, Asset[] Assets, bool Compress);

[JsonSerializable(typeof(Manifest))]
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal partial class CookJson : JsonSerializerContext;

public static class ContentCooker
{
    private const int Version = 3;

    public static async Task<(int Cooked, int Reused)> BuildAsync(string source, string output, bool compress = true)
    {
        Activity? activity = EngineDiagnostics.ActivitySource.HasListeners()
            ? EngineDiagnostics.ActivitySource.StartActivity("Aibou.ContentCook")
            : null;

        try
        {
            activity?.SetTag("aibou.cooker.source", Path.GetFullPath(source));
            activity?.SetTag("aibou.cooker.output", Path.GetFullPath(output));
            (int cooked, int reused) = await BuildCoreAsync(source, output, compress).ConfigureAwait(false);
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

    private static async Task<(int Cooked, int Reused)> BuildCoreAsync(string source, string output, bool compress)
    {
        source = Path.GetFullPath(source);
        output = Path.GetFullPath(output);
        if (!Directory.Exists(source))
        {
            throw new DirectoryNotFoundException($"Content directory '{source}' does not exist.");
        }

        string relative = Path.GetRelativePath(source, output);
        if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
        {
            throw new ArgumentException("Choose an output directory outside the content directory.");
        }

        string pak = Path.Combine(output, "content.pak");
        string manifest = Path.Combine(output, "manifest.json");
        Manifest? previous = ReadManifest(manifest, pak);
        var cache = previous?.Assets.ToDictionary(a => a.SourcePath) ?? [];
        var pipeline = new AssetCookingPipeline().Register(new LevelCooker()).Register(new PrefabCooker());
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var assets = new List<Asset>();
        var changed = new Dictionary<string, byte[]>();
        int reused = 0;

        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
        var files = Directory.EnumerateFiles(source, "*", options)
            .Select(file => Path.GetRelativePath(source, file).Replace(Path.DirectorySeparatorChar, '/'))
            .Order(StringComparer.Ordinal);
        foreach (string file in files)
        {
            IAssetCooker? cooker = pipeline.FindCooker(file);
            string path = cooker?.GetCookedRelativePath(file) ?? file;
            using Activity? assetActivity = EngineDiagnostics.ActivitySource.HasListeners()
                ? EngineDiagnostics.ActivitySource.StartActivity("Aibou.ContentCook.Asset")
                : null;
            assetActivity?.SetTag("aibou.cooker.source", file);
            assetActivity?.SetTag("aibou.cooker.output", path);
            assetActivity?.SetTag("aibou.cooker.name", cooker?.Name ?? "Copy");
            if (path.Contains('\\') || !paths.Add(path))
            {
                throw new InvalidDataException($"Invalid or duplicate archive path '{path}' from '{file}'.");
            }

            try
            {
                string fullPath = Path.Combine(source, file);
                if (cache.TryGetValue(file, out var cached) && cached.Path == path && cached.SourceSha256 == HashFile(fullPath))
                {
                    assets.Add(cached);
                    reused++;
                    assetActivity?.SetTag("aibou.cooker.cache_hit", true);
                    assetActivity?.SetTag("aibou.cooker.source_bytes", cached.SourceBytes);
                    assetActivity?.SetTag("aibou.cooker.cooked_bytes", cached.CookedBytes);
                    continue;
                }

                byte[] bytes = File.ReadAllBytes(fullPath);
                string hash = Convert.ToHexString(SHA256.HashData(bytes));
                byte[]? cooked = cooker switch
                {
                    LevelCooker => LevelCooker.CookBytes(bytes),
                    PrefabCooker => PrefabCooker.CookBytes(bytes),
                    _ => null
                };
                if (cooked != null)
                {
                    changed.Add(path, cooked);
                }
                else
                {
                    await AssetValidation.ValidateAsync(file, bytes);
                }

                string[] dependencies = GetDependencies(cooker, bytes);
                assets.Add(new Asset(file, path, hash, bytes.Length, cooked?.Length ?? bytes.Length, dependencies));
                assetActivity?.SetTag("aibou.cooker.cache_hit", false);
                assetActivity?.SetTag("aibou.cooker.source_bytes", bytes.Length);
                assetActivity?.SetTag("aibou.cooker.cooked_bytes", cooked?.Length ?? bytes.Length);
            }
            catch (Exception ex)
            {
                assetActivity?.SetStatus(ActivityStatusCode.Error, ex.Message);
                assetActivity?.SetTag("exception.type", ex.GetType().FullName);
                throw new InvalidDataException($"Cannot cook '{file}': {ex.Message}", ex);
            }
        }

        if (previous != null && previous.Compress == compress && previous.Assets.Length == assets.Count && reused == assets.Count)
        {
            return (0, reused);
        }

        Directory.CreateDirectory(output);
        string stagedPak = Path.Combine(output, Path.GetRandomFileName());
        string stagedManifest = Path.Combine(output, Path.GetRandomFileName());
        try
        {
            // Use the last successful archive as the cache. Only the current source set is repacked.
            using (var archive = previous == null ? null : AibouPakArchive.OpenFile(pak))
            using (var stream = new FileStream(stagedPak, FileMode.CreateNew))
            {
                AibouPakArchive.Create(stream, assets.Select(asset =>
                {
                    if (changed.TryGetValue(asset.Path, out var cooked))
                    {
                        return (asset.Path, cooked);
                    }

                    if (asset.Path != asset.SourcePath)
                    {
                        return (asset.Path, archive!.ReadBytes(asset.Path));
                    }

                    byte[] data = File.ReadAllBytes(Path.Combine(source, asset.SourcePath));
                    if (Convert.ToHexString(SHA256.HashData(data)) != asset.SourceSha256)
                    {
                        throw new IOException($"'{asset.SourcePath}' changed while cooking. Please retry.");
                    }

                    return (asset.Path, data);
                }), compress);
            }
            var result = new Manifest(Version, HashFile(stagedPak), [.. assets], compress);
            using (var stream = new FileStream(stagedManifest, FileMode.CreateNew))
            {
                JsonSerializer.Serialize(stream, result, CookJson.Default.Manifest);
            }

            File.Move(stagedPak, pak, overwrite: true);
            File.Move(stagedManifest, manifest, overwrite: true);
        }
        finally
        {
            File.Delete(stagedPak);
            File.Delete(stagedManifest);
        }
        return (assets.Count - reused, reused);
    }

    private static Manifest? ReadManifest(string manifest, string pak)
    {
        if (!File.Exists(manifest) && !File.Exists(pak))
        {
            return null;
        }

        if (!File.Exists(manifest))
        {
            throw new IOException($"Refusing to overwrite '{pak}' without its Aibou manifest.");
        }

        using var stream = File.OpenRead(manifest);
        Manifest? previous = JsonSerializer.Deserialize(stream, CookJson.Default.Manifest);
        if (previous is not { AibouCookVersion: > 0, Assets: not null, PakSha256: not null })
        {
            throw new InvalidDataException($"'{manifest}' is not an Aibou cook manifest. Choose another output directory.");
        }

        return previous.AibouCookVersion == Version && File.Exists(pak) && HashFile(pak) == previous.PakSha256
            ? previous : null;
    }

    private static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static string[] GetDependencies(IAssetCooker? cooker, byte[] sourceBytes)
    {
        var dependencies = new HashSet<string>(StringComparer.Ordinal);
        if (cooker is LevelCooker)
        {
            LevelDocument document = LevelLoader.DeserializeJson(sourceBytes);
            foreach (var entity in document.Entities)
            {
                if (!string.IsNullOrWhiteSpace(entity.Model))
                {
                    dependencies.Add(entity.Model);
                }
            }
        }
        else if (cooker is PrefabCooker)
        {
            PrefabDocument document = PrefabSerializer.DeserializeJson(sourceBytes);
            if (!string.IsNullOrWhiteSpace(document.BasePrefabUri))
            {
                dependencies.Add(document.BasePrefabUri);
            }

            foreach (var entity in document.Entities)
            {
                if (!string.IsNullOrWhiteSpace(entity.Model))
                {
                    dependencies.Add(entity.Model);
                }
            }
            if (document.Overrides is not null)
            {
                foreach (var propertyOverride in document.Overrides)
                {
                    if (!string.IsNullOrWhiteSpace(propertyOverride.Model))
                    {
                        dependencies.Add(propertyOverride.Model);
                    }
                }
            }
        }

        return dependencies.Order(StringComparer.Ordinal).ToArray();
    }
}
