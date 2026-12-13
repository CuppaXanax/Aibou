using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using StbImageSharp;

namespace Aibou.Content.Importers;

/// <summary>Represents aibou model package.</summary>
public sealed class AibouModelPackage
{
    /// <summary>Gets or sets the name.</summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>Gets the meshes.</summary>
    public List<AibouMesh> Meshes { get; } = [];
    /// <summary>Gets the mesh material indices.</summary>
    public List<int> MeshMaterialIndices { get; } = [];
    /// <summary>Gets the materials.</summary>
    public List<AibouMaterial> Materials { get; } = [];
    /// <summary>Gets the material texture indices.</summary>
    public List<Dictionary<string, int>> MaterialTextureIndices { get; } = [];
    /// <summary>Gets the textures.</summary>
    public List<AibouTexture> Textures { get; } = [];
    /// <summary>Gets or sets the skeleton.</summary>
    public AibouSkeleton? Skeleton { get; set; }
    /// <summary>Gets the animations.</summary>
    public List<AibouAnimationClip> Animations { get; } = [];
    /// <summary>Gets the expression morph map.</summary>
    public Dictionary<string, int> ExpressionMorphMap { get; } = new(StringComparer.OrdinalIgnoreCase);
}
