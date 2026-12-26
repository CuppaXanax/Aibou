using System.Numerics;

namespace Aibou.Content.Assets;

/// <summary>
/// Authorable character groom asset supporting strands, cards, or hybrid LODs with clump self-shadowing and
/// skeleton deformation binding.
/// </summary>
public sealed class AibouGroom
{
    /// <summary>Gets or sets the groom asset display name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets or sets the runtime representation mode (strands, cards, or hybrid).</summary>
    public GroomRepresentation Representation { get; init; } = GroomRepresentation.Hybrid;

    /// <summary>Gets or sets the head bone index propagated to the generated <see cref="AibouMesh"/>.</summary>
    public int HeadBoneIndex { get; init; } = -1;

    /// <summary>Gets or sets the global clump self-shadowing optical density in [0, 4].</summary>
    public float SelfShadowDensity { get; init; } = 0.85f;

    /// <summary>Gets or sets the authored strands.</summary>
    public GroomStrand[] Strands { get; init; } = [];

    /// <summary>Gets or sets the authored cards.</summary>
    public GroomCard[] Cards { get; init; } = [];

    /// <summary>Gets or sets the LOD chain; empty uses <see cref="CreateDefaultLods"/>.</summary>
    public GroomLodLevel[] Lods { get; init; } = [];

    /// <summary>Creates a 3-tier LOD chain with area-preserving width compensation.</summary>
    public static GroomLodLevel[] CreateDefaultLods(GroomRepresentation representation) => representation switch
    {
        GroomRepresentation.Cards =>
        [
            new GroomLodLevel(0, 0f, 1.0f, 1.0f, 8, UseCards: true),
            new GroomLodLevel(1, 2.0f, 0.6f, 1.25f, 4, UseCards: true)
        ],
        GroomRepresentation.Strands =>
        [
            new GroomLodLevel(0, 0f, 1.0f, 1.0f, 8, UseCards: false),
            new GroomLodLevel(1, 1.5f, 0.5f, 1.4142135f, 5, UseCards: false),
            new GroomLodLevel(2, 4.0f, 0.25f, 2.0f, 3, UseCards: false)
        ],
        _ =>
        [
            new GroomLodLevel(0, 0f, 1.0f, 1.0f, 8, UseCards: false),
            new GroomLodLevel(1, 1.5f, 0.5f, 1.4142135f, 4, UseCards: false),
            new GroomLodLevel(2, 3.5f, 1.0f, 1.0f, 4, UseCards: true)
        ]
    };

    /// <summary>Validates that the groom asset is well formed for serialization and mesh generation.</summary>
    public void Validate()
    {
        if (!float.IsFinite(SelfShadowDensity) || SelfShadowDensity is < 0f or > 4f)
        {
            throw new InvalidDataException($"Groom '{Name}' SelfShadowDensity must be finite and in [0, 4].");
        }

        if (Strands.Length == 0 && Cards.Length == 0)
        {
            throw new InvalidDataException($"Groom '{Name}' must contain at least one strand or card.");
        }

        for (int i = 0; i < Strands.Length; i++)
        {
            GroomStrand s = Strands[i];
            if (s.ControlPoints.Length < 2)
            {
                throw new InvalidDataException($"Groom '{Name}' strand {i} must have at least 2 control points.");
            }
            if (!float.IsFinite(s.RootWidth) || s.RootWidth <= 0f ||
                !float.IsFinite(s.TipWidth) || s.TipWidth < 0f)
            {
                throw new InvalidDataException($"Groom '{Name}' strand {i} widths must be finite and positive.");
            }
            if (!float.IsFinite(s.SelfShadowOpacity) || s.SelfShadowOpacity is < 0f or > 1f)
            {
                throw new InvalidDataException($"Groom '{Name}' strand {i} SelfShadowOpacity must be in [0, 1].");
            }
            foreach (Vector3 p in s.ControlPoints)
            {
                if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z))
                {
                    throw new InvalidDataException($"Groom '{Name}' strand {i} contains non-finite control points.");
                }
            }
        }

        for (int i = 0; i < Cards.Length; i++)
        {
            GroomCard c = Cards[i];
            if (c.CenterLine.Length < 2)
            {
                throw new InvalidDataException($"Groom '{Name}' card {i} must have at least 2 center-line points.");
            }
            if (c.Normals.Length != 0 && c.Normals.Length != c.CenterLine.Length)
            {
                throw new InvalidDataException($"Groom '{Name}' card {i} normals must be empty or match CenterLine length.");
            }
            if (!float.IsFinite(c.HalfWidth) || c.HalfWidth <= 0f)
            {
                throw new InvalidDataException($"Groom '{Name}' card {i} HalfWidth must be finite and positive.");
            }
            if (!float.IsFinite(c.SelfShadowOpacity) || c.SelfShadowOpacity is < 0f or > 1f)
            {
                throw new InvalidDataException($"Groom '{Name}' card {i} SelfShadowOpacity must be in [0, 1].");
            }
        }

        for (int i = 0; i < Lods.Length; i++)
        {
            GroomLodLevel lod = Lods[i];
            if (!float.IsFinite(lod.MaxScreenSpaceError) || lod.MaxScreenSpaceError < 0f ||
                !float.IsFinite(lod.StrandKeepRatio) || lod.StrandKeepRatio is <= 0f or > 1f ||
                !float.IsFinite(lod.WidthScale) || lod.WidthScale <= 0f ||
                lod.MaxSegmentsPerStrand < 1)
            {
                throw new InvalidDataException($"Groom '{Name}' LOD {i} has invalid parameters.");
            }
        }
    }
}
