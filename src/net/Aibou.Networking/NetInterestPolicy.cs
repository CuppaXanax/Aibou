namespace Aibou.Networking;

/// <summary>
/// Specifies the interest-management relevancy policy applied to a replicated network object.
/// </summary>
public enum NetInterestPolicy : byte
{
    /// <summary>
    /// The object is always relevant to every active connection regardless of distance.
    /// </summary>
    AlwaysRelevant = 0,

    /// <summary>
    /// The object is relevant only to its owning connection.
    /// </summary>
    OwnerOnly = 1,

    /// <summary>
    /// The object is filtered by 2D XZ spatial distance and hysteresis via <see cref="SpatialInterestFilter"/>.
    /// </summary>
    Spatial = 2,

    /// <summary>
    /// The object is relevant only to connections whose team bitmask overlaps the object's team bitmask.
    /// </summary>
    TeamMask = 3
}
