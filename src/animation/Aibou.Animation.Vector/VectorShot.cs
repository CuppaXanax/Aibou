namespace Aibou.Animation.Vector;

/// <summary>One cut with a local clock and an optional dialogue stem starting at frame zero.</summary>
public sealed class VectorShot
{
    /// <summary>Stable shot identifier.</summary>
    public required string Id { get; init; }
    /// <summary>Root symbol ID.</summary>
    public required string Symbol { get; init; }
    /// <summary>Duration in frames.</summary>
    public required int Frames { get; init; }
    /// <summary>Optional audio asset path relative to the document.</summary>
    public string? Audio { get; init; }
    /// <summary>Transcript for human review.</summary>
    public string? Dialogue { get; init; }
}
