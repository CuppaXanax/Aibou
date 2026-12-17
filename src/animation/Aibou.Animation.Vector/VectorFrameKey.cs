namespace Aibou.Animation.Vector;

/// <summary>Stable key identity, independent of its editable time.</summary>
public abstract class VectorFrameKey
{
    /// <summary>Stable ID within the track.</summary>
    public required string Id { get; init; }
    /// <summary>First exposed frame, inclusive.</summary>
    public int Frame { get; set; }
    /// <summary>Optional outgoing cubic easing [x1,y1,x2,y2].</summary>
    public float[]? Ease { get; init; }
}
