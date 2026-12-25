using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.Rendering;

/// <summary>CPU-side decomposition of render geometry bounds used by culling and view submission.</summary>
public readonly struct GeometryDecomposition
{
    /// <summary>Gets the axis-aligned bounds.</summary>
    public BoundingBox Bounds { get; }
    /// <summary>Gets the enclosing sphere.</summary>
    public BoundingSphere Sphere { get; }

    /// <summary>Creates an empty decomposition.</summary>
    public GeometryDecomposition()
    {
        Bounds = default;
        Sphere = default;
    }

    /// <summary>Creates a decomposition from an axis-aligned box.</summary>
    public GeometryDecomposition(BoundingBox bounds)
    {
        Bounds = bounds;
        Sphere = bounds.ToBoundingSphere();
    }

    /// <summary>Creates a decomposition from a center and half extents.</summary>
    public GeometryDecomposition(Vector3 center, Vector3 extents)
        : this(new BoundingBox(center - extents, center + extents)) { }

    /// <summary>Gets the eight corners in a stable winding-independent order.</summary>
    public void GetCorners(Span<Vector3> corners)
    {
        if (corners.Length < 8)
        {
            throw new ArgumentException("At least eight corner slots are required.", nameof(corners));
        }

        Vector3 min = Bounds.Min;
        Vector3 max = Bounds.Max;
        corners[0] = new Vector3(min.X, min.Y, min.Z);
        corners[1] = new Vector3(max.X, min.Y, min.Z);
        corners[2] = new Vector3(min.X, max.Y, min.Z);
        corners[3] = new Vector3(max.X, max.Y, min.Z);
        corners[4] = new Vector3(min.X, min.Y, max.Z);
        corners[5] = new Vector3(max.X, min.Y, max.Z);
        corners[6] = new Vector3(min.X, max.Y, max.Z);
        corners[7] = new Vector3(max.X, max.Y, max.Z);
    }

    /// <summary>Returns whether the decomposition intersects a view frustum.</summary>
    public bool Intersects(in RenderView view)
    {
        Matrix4x4 cullingViewProj = view.UnjitteredViewProj != default ? view.UnjitteredViewProj : view.ViewProj;
        return FrustumPlanes.FromViewProjection(in cullingViewProj, view.CullingJitterMarginNdc)
            .IntersectsSphere(Sphere.Center, Sphere.Radius);
    }
}
