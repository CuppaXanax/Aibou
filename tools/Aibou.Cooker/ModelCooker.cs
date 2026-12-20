using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Cooking;
using Aibou.Content.Importers;
using Aibou.Content.Serialization;

namespace Aibou.Cooker;

internal sealed class ModelCooker : IAssetCooker
{
    private readonly IAssetImporter[] _importers;

    internal ModelCooker()
        : this(new GltfSkinningOptions())
    {
    }

    internal ModelCooker(GltfSkinningOptions options)
        : this(new GltfAssetImporter(null, options), new VrmAssetImporter(options), new VrmaAssetImporter(), new PmxAssetImporter())
    {
        SkinningOptions = options;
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

        for (int i = 0; i < package.Meshes.Count; i++)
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
        }

        CookModelTextures(package, context.TargetPlatform);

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

    private static void CookModelTextures(AibouModelPackage package, string target)
    {
        AibouTexture[] sourceTextures = package.Textures.ToArray();
        var cookedTextures = new List<AibouTexture>(sourceTextures.Length);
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
                    AibouTexture source = sourceTextures[sourceIndex];
                    byte[] ktx2 = TextureCooker.EncodePixels(
                        source.RgbaPixels,
                        checked((int)source.Width),
                        checked((int)source.Height),
                        source.Name,
                        target,
                        colorSpace);
                    cookedIndex = cookedTextures.Count;
                    cookedTextures.Add(Ktx2TextureReader.Read(ktx2, source.Name));
                    variants.Add(key, cookedIndex);
                    sourceWasCooked[sourceIndex] = true;
                }

                bindings[slot] = cookedIndex;
            }
        }

        for (int sourceIndex = 0; sourceIndex < sourceTextures.Length; sourceIndex++)
        {
            if (sourceWasCooked[sourceIndex])
            {
                continue;
            }

            AibouTexture source = sourceTextures[sourceIndex];
            byte[] ktx2 = TextureCooker.EncodePixels(
                source.RgbaPixels,
                checked((int)source.Width),
                checked((int)source.Height),
                source.Name,
                target,
                TextureColorSpace.Linear);
            cookedTextures.Add(Ktx2TextureReader.Read(ktx2, source.Name));
        }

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
