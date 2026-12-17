namespace Aibou.Animation.Vector;

/// <summary>One named drawing or nested timeline.</summary>
public sealed class VectorArtwork
{
    /// <summary>Stable library ID.</summary>
    public required string Id { get; init; }
    /// <summary>Back-to-front layers, sharing the containing shot's clock.</summary>
    public List<VectorLayer> Layers { get; init; } = [];
}
