namespace Aibou.Navigation;

/// <summary>
/// Controls which navigation polygons are traversable and their relative traversal costs during pathfinding queries.
/// </summary>
public sealed class NavQueryFilter
{
    /// <summary>Maximum number of distinct navigation area identifiers supported by filters.</summary>
    public const int MaxAreas = 64;

    private readonly float[] _areaCosts = new float[MaxAreas];

    /// <summary>Gets a shared default filter allowing all flags with unit cost for every area.</summary>
    public static NavQueryFilter Default { get; } = new();

    /// <summary>Initializes a new <see cref="NavQueryFilter"/> with all flags included and unit area costs.</summary>
    public NavQueryFilter()
    {
        for (int i = 0; i < _areaCosts.Length; i++)
        {
            _areaCosts[i] = 1.0f;
        }
    }

    /// <summary>Gets or sets the bitmask of polygon flags that must overlap for a polygon to be traversable.</summary>
    public ushort IncludeFlags { get; set; } = ushort.MaxValue;

    /// <summary>Gets or sets the bitmask of polygon flags that disqualify a polygon from traversal.</summary>
    public ushort ExcludeFlags { get; set; }

    /// <summary>Gets the traversal cost multiplier for the specified navigation area.</summary>
    /// <param name="areaId">Area index in [0, 63].</param>
    public float GetAreaCost(int areaId)
    {
        if ((uint)areaId >= MaxAreas)
        {
            throw new ArgumentOutOfRangeException(nameof(areaId));
        }

        return _areaCosts[areaId];
    }

    /// <summary>Sets the traversal cost multiplier for the specified navigation area.</summary>
    /// <param name="areaId">Area index in [0, 63].</param>
    /// <param name="cost">Positive traversal cost multiplier (1.0 = normal).</param>
    public void SetAreaCost(int areaId, float cost)
    {
        if ((uint)areaId >= MaxAreas)
        {
            throw new ArgumentOutOfRangeException(nameof(areaId));
        }

        if (cost <= 0f || float.IsNaN(cost) || float.IsInfinity(cost))
        {
            throw new ArgumentOutOfRangeException(nameof(cost), "Area cost must be a positive finite number.");
        }

        _areaCosts[areaId] = cost;
    }

    /// <summary>Returns a read-only view of all area traversal costs.</summary>
    public ReadOnlySpan<float> AreaCosts => _areaCosts;
}
