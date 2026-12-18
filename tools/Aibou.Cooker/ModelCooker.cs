using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Cooking;
using Aibou.Content.Importers;
using Aibou.Content.Serialization;

namespace Aibou.Cooker;

internal sealed class ModelCooker : IAssetCooker
{
    private static readonly IAssetImporter[] Importers =
    [
        new GltfAssetImporter(),
        new VrmAssetImporter(),
        new PmxAssetImporter()
    ];

    public string Name => nameof(ModelCooker);
    public string AssetType => "model";
    public int Version => 1;

    public bool CanCook(string sourcePath) =>
        Path.GetExtension(sourcePath).ToLowerInvariant() is ".glb" or ".vrm" or ".pmx";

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
        IAssetImporter importer = Importers.FirstOrDefault(candidate => candidate.CanImport(context.SourceRelativePath))
            ?? throw new InvalidDataException(
                $"Model '{context.SourceRelativePath}' has no registered source importer. Use a binary .glb, .vrm, or .pmx asset.");

        AibouModelPackage package;
        using (var source = new MemoryStream(sourceBytes, writable: false))
        {
            package = await importer.ImportModelAsync(
                context.SourcePath,
                source,
                cancellationToken).ConfigureAwait(false);
        }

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
            }

            if (mesh.SmoothedNormals.Length != mesh.Vertices.Length)
            {
                mesh = new AibouMesh
                {
                    HeadBoneIndex = mesh.HeadBoneIndex,
                    Name = mesh.Name,
                    Vertices = mesh.Vertices,
                    Indices = mesh.Indices,
                    Lods = mesh.Lods,
                    Bounds = mesh.Bounds,
                    MorphTargets = mesh.MorphTargets,
                    SmoothedNormals = GeometryPreprocessor.ComputeSmoothedNormals(mesh)
                };
            }

            package.Meshes[i] = mesh;
        }

        for (int i = 0; i < package.Textures.Count; i++)
        {
            AibouTexture texture = package.Textures[i];
            string profilePath = GetTextureProfilePath(package, i, texture.Name);
            byte[] ktx2 = TextureCooker.EncodePixels(
                texture.RgbaPixels,
                checked((int)texture.Width),
                checked((int)texture.Height),
                profilePath,
                context.TargetPlatform);
            package.Textures[i] = Ktx2TextureReader.Read(ktx2, texture.Name);
        }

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
            AlignmentBytes: 16);
    }

    private static string GetTextureProfilePath(AibouModelPackage package, int textureIndex, string textureName)
    {
        foreach (Dictionary<string, int> bindings in package.MaterialTextureIndices)
        {
            foreach ((string slot, int index) in bindings)
            {
                if (index != textureIndex)
                {
                    continue;
                }

                if (slot.Contains("normal", StringComparison.OrdinalIgnoreCase))
                {
                    return textureName + "_normal";
                }

            }
        }

        return textureName;
    }
}
