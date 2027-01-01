using System.Security.Cryptography;
using BCnEncoder.Shared;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Cooking;
using Aibou.Content.Importers;
using Aibou.Content.Serialization;

namespace Aibou.Cooker;

internal sealed class ModelCooker : IAssetCooker
{
    private readonly IAssetImporter[] _importers;
    private readonly CookJobs _jobs = CookJobs.Serial;

    internal ModelCooker()
        : this(new GltfSkinningOptions())
    {
    }

    internal ModelCooker(GltfSkinningOptions options, CookJobs? jobs = null)
        : this(new GltfAssetImporter(null, options), new VrmAssetImporter(options), new VrmaAssetImporter(), new PmxAssetImporter())
    {
        SkinningOptions = options;
        _jobs = jobs ?? CookJobs.Serial;
    }

    internal GltfSkinningOptions? SkinningOptions { get; }

    internal ModelCooker(params IAssetImporter[] importers) =>
        _importers = importers ?? throw new ArgumentNullException(nameof(importers));

    public string Name => nameof(ModelCooker);
    public string AssetType => "model";
    public int Version => 3;

    public bool CanCook(string sourcePath) =>
        Path.GetExtension(sourcePath).ToLowerInvariant() is ".glb" or ".vrm" or ".vrma" or ".pmx";

    public string GetCookedRelativePath(string sourceRelativePath) =>
        Path.ChangeExtension(sourceRelativePath, ".aiboubin").Replace('\\', '/');

    public IReadOnlyList<AssetCookDependency> GetDependencies(ReadOnlySpan<byte> sourceBytes)
    {
        if (!sourceBytes.StartsWith("PMX "u8))
        {
            return [];
        }

        return PmxAssetImporter.GetExternalTexturePaths(sourceBytes)
            .Where(static path => !string.IsNullOrWhiteSpace(path) && !Path.IsPathRooted(path) && !path.Contains("://", StringComparison.Ordinal))
            .Where(static path =>
                !Path.GetExtension(path).Equals(".spa", StringComparison.OrdinalIgnoreCase) &&
                !Path.GetExtension(path).Equals(".sph", StringComparison.OrdinalIgnoreCase))
            .Select(static path => new AssetCookDependency(path, "texture"))
            .OrderBy(static dependency => dependency.Path, StringComparer.Ordinal)
            .ToArray();
    }

    public async ValueTask<AssetCookResult> CookAsync(
        AssetCookContext context,
        CancellationToken cancellationToken = default)
    {
        byte[] sourceBytes = await File.ReadAllBytesAsync(context.SourcePath, cancellationToken).ConfigureAwait(false);
        IAssetImporter importer = _importers.FirstOrDefault(candidate => candidate.CanImport(context.SourceRelativePath))
            ?? throw new InvalidDataException(
                $"Model '{context.SourceRelativePath}' has no registered source importer. Use a binary .glb, .vrm, .vrma, or .pmx asset.");

        ModelImportResult importResult;
        using (var source = new MemoryStream(sourceBytes, writable: false))
        {
            importResult = importer switch
            {
                GltfAssetImporter gltf => await gltf.ImportModelWithDiagnosticsAsync(
                    context.SourcePath,
                    source,
                    cancellationToken).ConfigureAwait(false),
                VrmAssetImporter vrm => await vrm.ImportModelWithDiagnosticsAsync(
                    context.SourcePath,
                    source,
                    cancellationToken).ConfigureAwait(false),
                _ => new ModelImportResult(
                    await importer.ImportModelAsync(
                        context.SourcePath,
                        source,
                        cancellationToken).ConfigureAwait(false),
                    [])
            };
        }

        AibouModelPackage package = importResult.Package;

        _jobs.For(package.Meshes.Count, i =>
        {
            AibouMesh mesh = package.Meshes[i];
            if (mesh.Lods.Length == 0 || mesh.Lods.Any(static lod => lod.Meshlets.Length == 0 && lod.IndexCount > 0))
            {
                mesh = GeometryPreprocessor.BuildLodsAndMeshlets(
                    mesh.Name,
                    mesh.Vertices,
                    mesh.Indices,
                    mesh.MorphTargets);
                mesh = new AibouMesh
                {
                    HeadBoneIndex = package.Meshes[i].HeadBoneIndex,
                    Name = mesh.Name,
                    Vertices = mesh.Vertices,
                    SkinInfluenceRanges = package.Meshes[i].SkinInfluenceRanges,
                    SkinInfluences = package.Meshes[i].SkinInfluences,
                    Indices = mesh.Indices,
                    Lods = mesh.Lods,
                    Bounds = mesh.Bounds,
                    MorphTargets = mesh.MorphTargets,
                    SmoothedNormals = mesh.SmoothedNormals
                };
            }

            if (mesh.SmoothedNormals.Length != mesh.Vertices.Length)
            {
                mesh = new AibouMesh
                {
                    HeadBoneIndex = mesh.HeadBoneIndex,
                    Name = mesh.Name,
                    Vertices = mesh.Vertices,
                    SkinInfluenceRanges = mesh.SkinInfluenceRanges,
                    SkinInfluences = mesh.SkinInfluences,
                    Indices = mesh.Indices,
                    Lods = mesh.Lods,
                    Bounds = mesh.Bounds,
                    MorphTargets = mesh.MorphTargets,
                    SmoothedNormals = GeometryPreprocessor.ComputeSmoothedNormals(mesh)
                };
            }

            package.Meshes[i] = mesh;
        });

        CookModelTextures(package, context.TargetPlatform, _jobs);

        await using var output = new FileStream(
            context.OutputPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        AibouBinaryCodec.WriteModelPackage(output, package);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        return new AssetCookResult(
            context.SourceRelativePath,
            context.OutputRelativePath,
            sourceBytes.LongLength,
            output.Length,
            false,
            Name,
            AlignmentBytes: 16,
            SkinningDiagnostics: importResult.SkinningDiagnostics);
    }

    private static void CookModelTextures(AibouModelPackage package, string target, CookJobs jobs)
    {
        AibouTexture[] sourceTextures = package.Textures.ToArray();
        var requests = new List<(AibouTexture Source, TextureColorSpace ColorSpace)>(sourceTextures.Length);
        var variants = new Dictionary<(int TextureIndex, TextureColorSpace ColorSpace), int>();
        var sourceWasCooked = new bool[sourceTextures.Length];
        foreach (Dictionary<string, int> bindings in package.MaterialTextureIndices)
        {
            foreach (string slot in bindings.Keys.ToArray())
            {
                int sourceIndex = bindings[slot];
                if ((uint)sourceIndex >= (uint)sourceTextures.Length)
                {
                    throw new InvalidDataException(
                        $"Model material slot '{slot}' references missing texture index {sourceIndex}.");
                }

                TextureColorSpace colorSpace = GetMaterialTextureColorSpace(slot);
                var key = (sourceIndex, colorSpace);
                if (!variants.TryGetValue(key, out int cookedIndex))
                {
                    cookedIndex = requests.Count;
                    requests.Add((sourceTextures[sourceIndex], colorSpace));
                    variants.Add(key, cookedIndex);
                    sourceWasCooked[sourceIndex] = true;
                }

                bindings[slot] = cookedIndex;
            }
        }

        for (int sourceIndex = 0; sourceIndex < sourceTextures.Length; sourceIndex++)
        {
            if (!sourceWasCooked[sourceIndex])
            {
                requests.Add((sourceTextures[sourceIndex], TextureColorSpace.Linear));
            }
        }

        // Toon materials often use one image in several slots, and models repeat blank images. Each is encoded once.
        var imageHashes = new string[requests.Count];
        jobs.For(requests.Count, i => imageHashes[i] = Convert.ToHexString(SHA256.HashData(requests[i].Source.RgbaPixels)));
        var images = new List<(AibouTexture Source, CompressionFormat Format)>();
        var imageIndices = new Dictionary<(string Hash, uint Width, uint Height, CompressionFormat Format), int>();
        var requestImages = new int[requests.Count];
        for (int i = 0; i < requests.Count; i++)
        {
            (AibouTexture source, TextureColorSpace colorSpace) = requests[i];
            CompressionFormat format = TextureCooker.GetFormat(source.Name, target, colorSpace);
            var key = (imageHashes[i], source.Width, source.Height, format);
            if (!imageIndices.TryGetValue(key, out requestImages[i]))
            {
                requestImages[i] = images.Count;
                imageIndices.Add(key, images.Count);
                images.Add((source, format));
            }
        }

        var encodedImages = new byte[images.Count][][];
        jobs.For(images.Count, i =>
        {
            (AibouTexture source, CompressionFormat format) = images[i];
            encodedImages[i] = TextureCooker.EncodeLevels(
                source.RgbaPixels,
                checked((int)source.Width),
                checked((int)source.Height),
                format,
                jobs);
        });

        var cookedTextures = new AibouTexture[requests.Count];
        jobs.For(requests.Count, i =>
        {
            (AibouTexture source, TextureColorSpace colorSpace) = requests[i];
            byte[] ktx2 = TextureCooker.EncodePixels(
                (int)source.Width,
                (int)source.Height,
                source.Name,
                target,
                colorSpace,
                encodedImages[requestImages[i]]);
            cookedTextures[i] = Ktx2TextureReader.Read(ktx2, source.Name);
        });

        package.Textures.Clear();
        package.Textures.AddRange(cookedTextures);
    }

    private static TextureColorSpace GetMaterialTextureColorSpace(string slot)
    {
        if (slot.Equals(MaterialParameterNames.BaseColor, StringComparison.OrdinalIgnoreCase) ||
            slot.Equals(MaterialParameterNames.Emissive, StringComparison.OrdinalIgnoreCase))
        {
            return TextureColorSpace.Srgb;
        }

        if (slot.Equals(MaterialParameterNames.Normal, StringComparison.OrdinalIgnoreCase))
        {
            return TextureColorSpace.Normal;
        }

        return TextureColorSpace.Linear;
    }
}
