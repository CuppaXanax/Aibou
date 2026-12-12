using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using StbImageSharp;

namespace Aibou.Content.Importers;

public sealed class AibouModelPackage
{
    public string Name { get; init; } = string.Empty;
    public List<AibouMesh> Meshes { get; } = [];
    public List<int> MeshMaterialIndices { get; } = [];
    public List<AibouMaterial> Materials { get; } = [];
    public List<Dictionary<string, int>> MaterialTextureIndices { get; } = [];
    public List<AibouTexture> Textures { get; } = [];
    public AibouSkeleton? Skeleton { get; set; }
    public List<AibouAnimationClip> Animations { get; } = [];
    public Dictionary<string, int> ExpressionMorphMap { get; } = new(StringComparer.OrdinalIgnoreCase);
}
