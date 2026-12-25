using System.Numerics;

namespace Aibou.Rendering.Rays;

/// <summary>A deterministic, allocation-free-per-query CPU triangle accelerator.</summary>
public sealed class CpuRayScene : IRayScene
{
    // Median splits need at most one pending sibling per bit of the primitive count.
    private const int TraversalCapacity = sizeof(int) * 8;
    private readonly RayTriangle[] _triangles;
    private readonly int[] _primitiveOrder;
    private readonly BvhNode[] _nodes;
    private readonly int _nodeCount;

    /// <summary>Copies and accelerates the supplied triangles in a deterministic BVH.</summary>
    public CpuRayScene(ReadOnlySpan<RayTriangle> triangles)
    {
        ValidateTriangles(triangles);
        _triangles = triangles.ToArray();
        BvhBuilder.Build(_triangles, out _primitiveOrder, out _nodes, out _nodeCount);
    }

    /// <summary>
    /// Updates vertex and surface data without changing the primitive identities or BVH topology.
    /// The triangle sequence must retain the order and instance/primitive identifiers used at construction.
    /// </summary>
    public void Refit(ReadOnlySpan<RayTriangle> triangles)
    {
        if (triangles.Length != _triangles.Length)
        {
            throw new ArgumentException("A refit must contain the same primitives as the original scene.", nameof(triangles));
        }

        ValidateTriangles(triangles);
        for (int i = 0; i < triangles.Length; i++)
        {
            if (triangles[i].InstanceId != _triangles[i].InstanceId
                || triangles[i].PrimitiveIndex != _triangles[i].PrimitiveIndex)
            {
                throw new ArgumentException("A refit must retain the original instance and primitive identifiers in order.", nameof(triangles));
            }
        }

        triangles.CopyTo(_triangles);
        RefitBounds();
    }

    /// <summary>Returns the nearest covered triangle hit within the ray segment.</summary>
    public bool Trace(in RaySegment ray, out RayHit hit)
    {
        ray.Validate();
        hit = default;
        if (_nodeCount == 0)
        {
            return false;
        }

        Span<int> stack = stackalloc int[TraversalCapacity];
        int stackCount = 0;
        stack[stackCount++] = 0;
        float closestDistance = ray.MaxDistance;
        int closestPrimitive = int.MaxValue;
        bool found = false;
        RayHit closestHit = default;

        while (stackCount > 0)
        {
            BvhNode node = _nodes[stack[--stackCount]];
            if (!node.Bounds.Intersects(in ray, closestDistance, out _))
            {
                continue;
            }

            if (node.IsLeaf)
            {
                int end = node.FirstPrimitive + node.PrimitiveCount;
                for (int i = node.FirstPrimitive; i < end; i++)
                {
                    int primitiveIndex = _primitiveOrder[i];
                    RayTriangle triangle = _triangles[primitiveIndex];
                    if (!TryIntersectTriangle(in triangle, in ray, closestDistance, out float distance, out Vector2 barycentrics))
                    {
                        continue;
                    }

                    if (!RayHitResolver.TryResolve(in triangle, in ray, distance, barycentrics, out RayHit candidate))
                    {
                        continue;
                    }

                    if (!found || distance < closestDistance || (distance == closestDistance && primitiveIndex < closestPrimitive))
                    {
                        found = true;
                        closestDistance = distance;
                        closestPrimitive = primitiveIndex;
                        closestHit = candidate;
                    }
                }

                continue;
            }

            BvhNode left = _nodes[node.Left];
            BvhNode right = _nodes[node.Right];
            bool hitsLeft = left.Bounds.Intersects(in ray, closestDistance, out float leftNear);
            bool hitsRight = right.Bounds.Intersects(in ray, closestDistance, out float rightNear);
            if (hitsLeft && hitsRight)
            {
                if (leftNear <= rightNear)
                {
                    stack[stackCount++] = node.Right;
                    stack[stackCount++] = node.Left;
                }
                else
                {
                    stack[stackCount++] = node.Left;
                    stack[stackCount++] = node.Right;
                }
            }
            else if (hitsLeft)
            {
                stack[stackCount++] = node.Left;
            }
            else if (hitsRight)
            {
                stack[stackCount++] = node.Right;
            }
        }

        hit = closestHit;
        return found;
    }

    /// <summary>Returns as soon as a covered triangle is found within the ray segment.</summary>
    public bool Occluded(in RaySegment ray)
    {
        ray.Validate();
        if (_nodeCount == 0)
        {
            return false;
        }

        Span<int> stack = stackalloc int[TraversalCapacity];
        int stackCount = 0;
        stack[stackCount++] = 0;

        while (stackCount > 0)
        {
            BvhNode node = _nodes[stack[--stackCount]];
            if (!node.Bounds.Intersects(in ray, ray.MaxDistance, out _))
            {
                continue;
            }

            if (node.IsLeaf)
            {
                int end = node.FirstPrimitive + node.PrimitiveCount;
                for (int i = node.FirstPrimitive; i < end; i++)
                {
                    RayTriangle triangle = _triangles[_primitiveOrder[i]];
                    if (TryIntersectTriangle(in triangle, in ray, ray.MaxDistance, out float distance, out Vector2 barycentrics)
                        && RayHitResolver.TryResolve(in triangle, in ray, distance, barycentrics, out _))
                    {
                        return true;
                    }
                }

                continue;
            }

            BvhNode left = _nodes[node.Left];
            BvhNode right = _nodes[node.Right];
            bool hitsLeft = left.Bounds.Intersects(in ray, ray.MaxDistance, out float leftNear);
            bool hitsRight = right.Bounds.Intersects(in ray, ray.MaxDistance, out float rightNear);
            if (hitsLeft && hitsRight)
            {
                if (leftNear <= rightNear)
                {
                    stack[stackCount++] = node.Right;
                    stack[stackCount++] = node.Left;
                }
                else
                {
                    stack[stackCount++] = node.Left;
                    stack[stackCount++] = node.Right;
                }
            }
            else if (hitsLeft)
            {
                stack[stackCount++] = node.Left;
            }
            else if (hitsRight)
            {
                stack[stackCount++] = node.Right;
            }
        }

        return false;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
    }

    private void RefitBounds()
    {
        for (int i = _nodeCount - 1; i >= 0; i--)
        {
            ref BvhNode node = ref _nodes[i];
            if (node.IsLeaf)
            {
                BvhBounds bounds = BvhBounds.FromTriangle(_triangles[_primitiveOrder[node.FirstPrimitive]]);
                for (int primitive = node.FirstPrimitive + 1; primitive < node.FirstPrimitive + node.PrimitiveCount; primitive++)
                {
                    BvhBounds primitiveBounds = BvhBounds.FromTriangle(_triangles[_primitiveOrder[primitive]]);
                    bounds.Include(primitiveBounds);
                }

                node.Bounds = bounds;
            }
            else
            {
                node.Bounds = BvhBounds.Union(_nodes[node.Left].Bounds, _nodes[node.Right].Bounds);
            }
        }
    }

    private static void ValidateTriangles(ReadOnlySpan<RayTriangle> triangles)
    {
        for (int i = 0; i < triangles.Length; i++)
        {
            triangles[i].Validate();
        }
    }

    private static bool TryIntersectTriangle(
        in RayTriangle triangle,
        in RaySegment ray,
        float maxDistance,
        out float distance,
        out Vector2 barycentrics)
    {
        Vector3 a = triangle.A.Position;
        Vector3 edge1 = triangle.B.Position - a;
        Vector3 edge2 = triangle.C.Position - a;

        double e1x = edge1.X, e1y = edge1.Y, e1z = edge1.Z;
        double e2x = edge2.X, e2y = edge2.Y, e2z = edge2.Z;
        double dx = ray.Direction.X, dy = ray.Direction.Y, dz = ray.Direction.Z;
        double px = (dy * e2z) - (dz * e2y);
        double py = (dz * e2x) - (dx * e2z);
        double pz = (dx * e2y) - (dy * e2x);
        double determinant = (e1x * px) + (e1y * py) + (e1z * pz);
        double scale = System.Math.Sqrt(
            ((e1x * e1x) + (e1y * e1y) + (e1z * e1z))
            * ((e2x * e2x) + (e2y * e2y) + (e2z * e2z))
            * ((dx * dx) + (dy * dy) + (dz * dz)));

        distance = 0f;
        barycentrics = default;
        if (!double.IsFinite(determinant) || !double.IsFinite(scale) || scale == 0d || System.Math.Abs(determinant) <= scale * 1e-14d)
        {
            return false;
        }

        Vector3 originToA = ray.Origin - a;
        double tx = originToA.X, ty = originToA.Y, tz = originToA.Z;
        double inverseDeterminant = 1d / determinant;
        double b = ((tx * px) + (ty * py) + (tz * pz)) * inverseDeterminant;
        if (b < 0d || b > 1d)
        {
            return false;
        }

        double qx = (ty * e1z) - (tz * e1y);
        double qy = (tz * e1x) - (tx * e1z);
        double qz = (tx * e1y) - (ty * e1x);
        double c = ((dx * qx) + (dy * qy) + (dz * qz)) * inverseDeterminant;
        if (c < 0d || b + c > 1d)
        {
            return false;
        }

        double t = ((e2x * qx) + (e2y * qy) + (e2z * qz)) * inverseDeterminant;
        if (!double.IsFinite(t) || t < ray.MinDistance || t > System.Math.Min(ray.MaxDistance, maxDistance) || t > float.MaxValue)
        {
            return false;
        }

        distance = (float)t;
        barycentrics = new Vector2((float)b, (float)c);
        return float.IsFinite(distance) && IsFinite(barycentrics);
    }

    private static bool IsFinite(Vector2 value) => float.IsFinite(value.X) && float.IsFinite(value.Y);
}
