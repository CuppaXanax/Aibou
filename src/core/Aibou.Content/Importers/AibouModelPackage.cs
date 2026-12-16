using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using StbImageSharp;

namespace Aibou.Content.Importers;

/// <summary>Decoded model-import staging data containing meshes, scene nodes, materials, textures, skeleton, animations, and expressions.</summary>
public sealed class AibouModelPackage
{
    /// <summary>Gets or sets the imported model's display name.</summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>Gets the meshes.</summary>
    public List<AibouMesh> Meshes { get; } = [];
    /// <summary>Gets the rigid scene in parent-first order. Node primitive ranges index <see cref="Meshes"/>.</summary>
    public List<ModelNode> Nodes { get; } = [];

    internal BoundingBox ComputeBounds()
    {
        BoundingBox result = BoundingBox.Empty;
        if (Nodes.Count == 0)
        {
            foreach (var mesh in Meshes)
            {
                result.Encapsulate(mesh.Bounds.Min);
                result.Encapsulate(mesh.Bounds.Max);
            }
            return result;
        }

        var world = new Matrix4x4[Nodes.Count];
        for (int i = 0; i < Nodes.Count; ++i)
        {
            ModelNode node = Nodes[i];
            world[i] = node.LocalTransform.ToMatrix();
            if (node.ParentIndex >= 0)
            {
                world[i] *= world[node.ParentIndex];
            }

            for (int j = 0; j < node.PrimitiveCount; ++j)
            {
                BoundingBox box = Meshes[node.FirstPrimitive + j].Bounds;
                for (int corner = 0; corner < 8; ++corner)
                {
                    Vector3 p = new((corner & 1) == 0 ? box.Min.X : box.Max.X,
                        (corner & 2) == 0 ? box.Min.Y : box.Max.Y, (corner & 4) == 0 ? box.Min.Z : box.Max.Z);
                    result.Encapsulate(Vector3.Transform(p, world[i]));
                }
            }
        }
        return result;
    }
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
