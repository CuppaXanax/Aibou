namespace Aibou.Rendering.Outdoors;

/// <summary>Water body shape category.</summary>
public enum WaterBodyKind
{
    /// <summary>Polyline channel with a fixed bank width.</summary>
    River,
    /// <summary>Radial lake basin.</summary>
    Lake,
    /// <summary>Unbounded ocean surface.</summary>
    Ocean
}
