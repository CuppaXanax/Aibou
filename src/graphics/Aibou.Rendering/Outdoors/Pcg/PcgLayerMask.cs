namespace Aibou.Rendering.Outdoors.Pcg;

/// <summary>Semantic masks used to classify and filter generated placements.</summary>
[Flags]
public enum PcgLayerMask : uint
{
    /// <summary>No assigned layer.</summary>
    None = 0,
    /// <summary>Grass cover.</summary>
    Grass = 1 << 0,
    /// <summary>Shrub cover.</summary>
    Shrub = 1 << 1,
    /// <summary>Tree cover.</summary>
    Tree = 1 << 2,
    /// <summary>Rock or cliff cover.</summary>
    Rock = 1 << 3,
    /// <summary>Sand or beach cover.</summary>
    Sand = 1 << 4,
    /// <summary>Wetland cover.</summary>
    Wetland = 1 << 5,
    /// <summary>Road corridor.</summary>
    Road = 1 << 6,
    /// <summary>River corridor.</summary>
    River = 1 << 7,
}
