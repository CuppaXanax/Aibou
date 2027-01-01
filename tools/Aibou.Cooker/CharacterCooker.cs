using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Security.Cryptography;
using Aibou.Content.Cooking;
using Aibou.Rendering.Anime;

namespace Aibou.Cooker;

internal sealed class CharacterCooker(string assembly, string name, string entry, byte[] fingerprint, string output, CookJobs jobs)
    : IAssetCookerSyntheticSource
{
    public string Name => "CharacterCooker";
    public string AssetType => "character";
    public int Version => 1;
    public string SyntheticSourcePath => $"Models/{name}.aiboubuilder";
    public ReadOnlyMemory<byte> SyntheticSourceBytes => fingerprint;
    public string GetCookedRelativePath(string sourceRelativePath) => $"Models/{name}.aibouchar";
    public bool CanCook(string sourcePath) => sourcePath.Replace('\\', '/').EndsWith("/" + SyntheticSourcePath, StringComparison.Ordinal)
        || sourcePath == SyntheticSourcePath;
    public IReadOnlyList<AssetCookDependency> GetDependencies(ReadOnlySpan<byte> sourceBytes) => [];

    internal static IEnumerable<CharacterCooker> Discover(IEnumerable<string> assemblies, string output, CookJobs jobs)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in assemblies.Select(Path.GetFullPath).Distinct(StringComparer.Ordinal))
        {
            if (!File.Exists(path)) { continue; }
            using var stream = File.OpenRead(path);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata) { continue; }
            var reader = pe.GetMetadataReader();
            if (!reader.IsAssembly) { continue; }
            byte[]? hash = null;
            foreach (var handle in reader.GetAssemblyDefinition().GetCustomAttributes())
            {
                var attr = reader.GetCustomAttribute(handle);
                if (attr.Constructor.Kind != HandleKind.MemberReference) { continue; }
                var parent = reader.GetMemberReference((MemberReferenceHandle)attr.Constructor).Parent;
                if (parent.Kind != HandleKind.TypeReference) { continue; }
                var type = reader.GetTypeReference((TypeReferenceHandle)parent);
                if (!reader.StringComparer.Equals(type.Name, "AssemblyMetadataAttribute") ||
                    !reader.StringComparer.Equals(type.Namespace, "System.Reflection")) { continue; }
                var blob = reader.GetBlobReader(attr.Value);
                const string Prefix = "Aibou.Model.";
                if (blob.ReadUInt16() != 1 || blob.ReadSerializedString() is not string key ||
                    !key.StartsWith(Prefix, StringComparison.Ordinal)) { continue; }
                string id = key[Prefix.Length..];
                if (id.Length == 0 || !id.All(c => char.IsLetterOrDigit(c) || c == '_') || !names.Add(id))
                {
                    throw new InvalidDataException($"Invalid or duplicate character model '{id}' in {path}.");
                }
                hash ??= Fingerprint(path);
                yield return new(path, id, blob.ReadSerializedString()!, hash, output, jobs);
            }
        }
    }

    // The authoring project is the invalidation boundary. Include copy-local libraries, not the game.
    private static byte[] Fingerprint(string assembly)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string file in Directory.EnumerateFiles(Path.GetDirectoryName(assembly)!, "*.dll").Order(StringComparer.Ordinal))
        {
            using var input = File.OpenRead(file);
            hash.AppendData(SHA256.HashData(input));
        }
        return hash.GetHashAndReset();
    }

    private sealed class BuilderContext(string directory) : AssemblyLoadContext(isCollectible: true)
    {
        [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The desktop cooker loads untrimmed authoring projects only.")]
        protected override Assembly? Load(AssemblyName name)
        {
            // Share the cooker's runtime contracts. Authoring-only dependencies live next to the builder.
            try
            {
                return Default.LoadFromAssemblyName(name);
            }
            catch (FileNotFoundException)
            {
                string path = Path.Combine(directory, name.Name + ".dll");
                return File.Exists(path) ? LoadFromAssemblyPath(path) : null;
            }
        }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The desktop cooker loads untrimmed authoring projects only.")]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Builder methods live in the untrimmed input assembly.")]
    public ValueTask<AssetCookResult> CookAsync(AssetCookContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var loader = new BuilderContext(Path.GetDirectoryName(assembly)!);
        var previous = ModelWork.Scheduler.Value;
        try
        {
            ModelWork.Scheduler.Value = jobs.For;
            string[] parts = entry.Split(':');
            var type = loader.LoadFromAssemblyPath(assembly).GetType(parts[0], throwOnError: true)!;
            var method = type.GetMethod(parts[1], 0, BindingFlags.Static | BindingFlags.Public, Type.EmptyTypes)
                ?? throw new MissingMethodException(entry);
            AnimeCharacter character = method.CreateDelegate<Func<AnimeCharacter>>()();
            using var file = File.Create(context.OutputPath);
            CharacterAsset.Write(file, character);
            var options = method.GetCustomAttribute<CharacterModelAttribute>();
            if (options is { Glb: true } or { Vrm: true })
            {
                CharacterExport.Write(character, options, Path.Combine(output, "exports"));
            }
            return ValueTask.FromResult(new AssetCookResult(SyntheticSourcePath, context.OutputRelativePath,
                fingerprint.Length, file.Length, false, Name));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            throw new InvalidDataException($"Character '{name}' ({entry}): {error.GetBaseException().Message}", error);
        }
        finally
        {
            ModelWork.Scheduler.Value = previous;
            loader.Unload();
        }
    }
}
