using System.Numerics;
using Aibou.Rendering.Outdoors.Pcg;

namespace Aibou.Rendering.Outdoors;

/// <summary>Authored water region and flow metadata for rivers, lakes, and oceans.</summary>
public sealed record WaterBodyDescriptor
{
    private WaterBodyDescriptor(WaterBodyKind kind, float level, Vector2 flow, PcgSpline? spline,
        float width, Vector2 center, float radius)
    {
        if (!float.IsFinite(level) || !float.IsFinite(flow.X) || !float.IsFinite(flow.Y))
        {
            throw new ArgumentOutOfRangeException(nameof(level));
        }

        if (!float.IsFinite(width) || width < 0f || !float.IsFinite(radius) || radius < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        Kind = kind;
        Level = level;
        Flow = flow;
        Spline = spline;
        Width = width;
        Center = center;
        Radius = radius;
    }

    /// <summary>Body geometry type.</summary>
    public WaterBodyKind Kind { get; }
    /// <summary>Base water elevation.</summary>
    public float Level { get; }
    /// <summary>Horizontal current velocity in metres per second.</summary>
    public Vector2 Flow { get; }
    /// <summary>River centerline, or null for non-river bodies.</summary>
    public PcgSpline? Spline { get; }
    /// <summary>River half-width.</summary>
    public float Width { get; }
    /// <summary>Lake center.</summary>
    public Vector2 Center { get; }
    /// <summary>Lake radius.</summary>
    public float Radius { get; }

    /// <summary>Creates a spline-shaped river descriptor.</summary>
    public static WaterBodyDescriptor River(PcgSpline spline, float width, float level, Vector2 flow)
    {
        ArgumentNullException.ThrowIfNull(spline);
        if (!float.IsFinite(width) || width <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        return new(WaterBodyKind.River, level, flow, spline, width, default, 0f);
    }

    /// <summary>Creates a circular lake descriptor.</summary>
    public static WaterBodyDescriptor Lake(Vector2 center, float radius, float level)
    {
        if (!float.IsFinite(center.X) || !float.IsFinite(center.Y) || !float.IsFinite(radius) || radius <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(radius));
        }

        return new(WaterBodyKind.Lake, level, default, null, 0f, center, radius);
    }

    /// <summary>Creates an unbounded ocean descriptor.</summary>
    public static WaterBodyDescriptor Ocean(float level, Vector2 flow = default) =>
        new(WaterBodyKind.Ocean, level, flow, null, 0f, default, 0f);

    /// <summary>Tests whether a global position lies within the body footprint.</summary>
    public bool Contains(double x, double z) => Kind switch
    {
        WaterBodyKind.River => Spline!.Distance(x, z) <= Width,
        WaterBodyKind.Lake => Vector2.DistanceSquared(new((float)x, (float)z), Center) <= Radius * Radius,
        _ => true
    };
}
