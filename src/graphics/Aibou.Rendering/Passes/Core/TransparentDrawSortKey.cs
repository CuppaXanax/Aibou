namespace Aibou.Rendering.Passes;

/// <summary>
/// Sort key for back-to-front ordering of transparent draw instances without managed allocations.
/// </summary>
internal readonly struct TransparentDrawSortKey
{
    /// <summary>
    /// Gets the index of the scene instance in the active instance span.
    /// </summary>
    public int InstanceIndex { get; }

    /// <summary>
    /// Gets the squared distance from the active view camera to the instance origin.
    /// </summary>
    public float DistanceSq { get; }

    /// <summary>
    /// Initializes a new <see cref="TransparentDrawSortKey"/>.
    /// </summary>
    /// <param name="instanceIndex">The instance index.</param>
    /// <param name="distanceSq">The squared camera distance.</param>
    public TransparentDrawSortKey(int instanceIndex, float distanceSq)
    {
        InstanceIndex = instanceIndex;
        DistanceSq = distanceSq;
    }
}
