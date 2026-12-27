using Aibou.Content;
using Aibou.Content.Assets;

namespace Aibou.Rendering.Outdoors.Pcg;

/// <summary>A mesh/material prototype and its relative selection weight.</summary>
public readonly struct PcgWeightedPrototype
{
    /// <summary>Creates a weighted mesh/material prototype.</summary>
    public PcgWeightedPrototype(AssetHandle<AibouMesh> mesh, AssetHandle<AibouMaterial> material, float weight)
    {
        Mesh = mesh;
        Material = material;
        Weight = weight;
    }

    /// <summary>Creates an empty prototype value.</summary>
    public PcgWeightedPrototype()
    {
        Mesh = default;
        Material = default;
        Weight = 0f;
    }

    /// <summary>Prototype mesh asset.</summary>
    public AssetHandle<AibouMesh> Mesh { get; }
    /// <summary>Prototype material asset.</summary>
    public AssetHandle<AibouMaterial> Material { get; }
    /// <summary>Relative chance of selecting this prototype.</summary>
    public float Weight { get; }
}
