namespace Aibou.Rendering.Passes;

/// <summary>
/// Value-type comparer that orders <see cref="TransparentDrawSortKey"/> entries back-to-front (descending camera distance) without boxing.
/// </summary>
internal readonly struct TransparentDrawSortKeyComparer : IComparer<TransparentDrawSortKey>
{
    /// <inheritdoc />
    public int Compare(TransparentDrawSortKey x, TransparentDrawSortKey y) =>
        y.DistanceSq.CompareTo(x.DistanceSq);
}
