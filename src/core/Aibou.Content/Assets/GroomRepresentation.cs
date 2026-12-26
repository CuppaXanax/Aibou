namespace Aibou.Content.Assets;

/// <summary>Selects how an authored <see cref="AibouGroom"/> is represented at runtime.</summary>
public enum GroomRepresentation : byte
{
    /// <summary>Tessellated hair strand ribbons with area-preserving LOD decimation.</summary>
    Strands = 0,

    /// <summary>Authored curved hair cards with tangent flow and clump self-shadowing.</summary>
    Cards = 1,

    /// <summary>Strands at near LODs transitioning to cards at distant LODs.</summary>
    Hybrid = 2
}
