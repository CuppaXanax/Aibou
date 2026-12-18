using System.Numerics;
using Aibou.Core.Math;
using Xunit;

namespace Aibou.UnitTests;

public sealed class EberlyGeometryTests
{
    [Fact]
    public void OrientedBoundingBox_SatHandlesFaceAndEdgeAxes()
    {
        OrientedBoundingBox unit = new(Vector3.Zero, Quaternion.Identity, Vector3.One);
        OrientedBoundingBox faceOverlap = new(new Vector3(1.5f, 0f, 0f), Quaternion.Identity, Vector3.One);
        OrientedBoundingBox faceSeparated = new(new Vector3(2.01f, 0f, 0f), Quaternion.Identity, Vector3.One);
        Assert.True(unit.Intersects(faceOverlap));
        Assert.False(unit.Intersects(faceSeparated));

        Quaternion tilt = Quaternion.CreateFromYawPitchRoll(0.7f, 0.8f, 0.4f);
        OrientedBoundingBox thin = new(Vector3.Zero, tilt, new Vector3(2f, 0.12f, 0.12f));
        OrientedBoundingBox edgeOverlap = new(new Vector3(0.4f, 0.1f, 0f), Quaternion.CreateFromYawPitchRoll(-0.4f, 0.3f, 0.2f), new Vector3(1.8f, 0.12f, 0.12f));
        OrientedBoundingBox edgeSeparated = new(new Vector3(-1.579269f, -0.883442f, -0.219134f), Quaternion.CreateFromYawPitchRoll(-0.4f, 0.3f, 0.2f), new Vector3(1.8f, 0.12f, 0.12f));
        Assert.True(thin.Intersects(edgeOverlap));
        Assert.False(thin.Intersects(edgeSeparated));

        OrientedBoundingBox parallel = new(new Vector3(1.9f, 0f, 0f), Quaternion.Identity, Vector3.One);
        Assert.True(unit.Intersects(parallel));
    }

    [Fact]
    public void OrientedBoundingBox_ContainmentClosestPointSphereAndRayUseLocalFrame()
    {
        Quaternion rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f);
        OrientedBoundingBox box = new(Vector3.Zero, rotation, new Vector3(2f, 1f, 1f));
        Assert.True(box.Contains(new Vector3(0f, 1.5f, 0f)));
        Assert.False(box.Contains(new Vector3(0f, 2.1f, 0f)));
        Assert.True(Vector3.Distance(box.ClosestPoint(new Vector3(0f, 3f, 0f)), new Vector3(0f, 2f, 0f)) < 1e-5f);
        Assert.True(box.Intersects(new BoundingSphere(new Vector3(0f, 2.4f, 0f), 0.5f)));
        Assert.False(box.Intersects(new BoundingSphere(new Vector3(0f, 3f, 0f), 0.5f)));

        Assert.True(box.TryIntersectRay(new Vector3(0f, -4f, 0f), Vector3.UnitY, out float distance));
        Assert.InRange(distance, 1.9999f, 2.0001f);
        Assert.False(box.TryIntersectRay(new Vector3(0f, -4f, 0f), -Vector3.UnitY, out _));
    }

    [Fact]
    public void OrientedBoundingBox_FromMatrixTransformsCenterAndExtents()
    {
        BoundingBox local = new(new Vector3(-1f, -2f, -3f), new Vector3(1f, 2f, 3f));
        Matrix4x4 world = Matrix4x4.CreateScale(2f, 3f, 4f) *
                          Matrix4x4.CreateRotationY(MathF.PI / 2f) *
                          Matrix4x4.CreateTranslation(5f, 6f, 7f);
        OrientedBoundingBox transformed = OrientedBoundingBox.FromMatrix(in local, in world);

        Assert.True(Vector3.Distance(transformed.Center, new Vector3(5f, 6f, 7f)) < 1e-5f);
        Assert.True(Vector3.Distance(transformed.HalfExtents, new Vector3(2f, 6f, 12f)) < 1e-4f);
        transformed.GetAxes(out Vector3 x, out Vector3 y, out Vector3 z);
        Assert.True(MathF.Abs(Vector3.Dot(x, y)) < 1e-5f);
        Assert.True(MathF.Abs(Vector3.Dot(y, z)) < 1e-5f);
    }

    [Fact]
    public void ClosestPointsBetweenSegments_HandlesDegenerateParallelAndSkewCases()
    {
        float pointDistance = GeometryMath.ClosestPointsBetweenSegments(
            Vector3.Zero, Vector3.Zero, new Vector3(0f, 3f, 0f), new Vector3(0f, 3f, 0f),
            out Vector3 p1, out Vector3 p2);
        Assert.Equal(3f, pointDistance, 5);
        Assert.Equal(Vector3.Zero, p1);
        Assert.Equal(new Vector3(0f, 3f, 0f), p2);

        float parallelDistance = GeometryMath.ClosestPointsBetweenSegments(
            Vector3.Zero, new Vector3(4f, 0f, 0f), new Vector3(1f, 2f, 0f), new Vector3(3f, 2f, 0f),
            out Vector3 parallel1, out Vector3 parallel2);
        Assert.Equal(2f, parallelDistance, 5);
        Assert.Equal(2f, Vector3.Distance(parallel1, parallel2), 5);

        float skewDistance = GeometryMath.ClosestPointsBetweenSegments(
            Vector3.Zero, Vector3.UnitX, new Vector3(0.5f, -1f, 2f), new Vector3(0.5f, 1f, 2f),
            out Vector3 skew1, out Vector3 skew2);
        Assert.Equal(2f, skewDistance, 5);
        Assert.True(Vector3.Distance(skew1, new Vector3(0.5f, 0f, 0f)) < 1e-5f);
        Assert.True(Vector3.Distance(skew2, new Vector3(0.5f, 0f, 2f)) < 1e-5f);

        float shortDistance = GeometryMath.ClosestPointsBetweenSegments(
            Vector3.Zero, new Vector3(0.001f, 0f, 0f), new Vector3(0.0005f, -0.001f, 0f), new Vector3(0.0005f, 0.001f, 0f),
            out Vector3 short1, out Vector3 short2);
        Assert.Equal(0f, shortDistance, 6);
        Assert.True(Vector3.Distance(short1, short2) < 1e-6f);

        float crossingDistance = GeometryMath.ClosestPointsBetweenSegments(
            Vector3.Zero, Vector3.UnitX, new Vector3(0.5f, -1f, 0f), new Vector3(0.5f, 1f, 0f),
            out _, out _);
        Assert.Equal(0f, crossingDistance, 5);
    }

    [Fact]
    public void Capsule_ContainsClosestPointAndIntersectionsAreCorrect()
    {
        Capsule capsule = new(new Vector3(0f, -1f, 0f), new Vector3(0f, 1f, 0f), 0.5f);
        Assert.Equal(Vector3.Zero, capsule.Center);
        Assert.Equal(2f, capsule.SegmentLength, 5);
        Assert.True(capsule.Contains(new Vector3(0.4f, 0f, 0f)));
        Assert.False(capsule.Contains(new Vector3(0.6f, 0f, 0f)));
        Assert.True(Vector3.Distance(capsule.ClosestPoint(new Vector3(2f, 0f, 0f)), new Vector3(0.5f, 0f, 0f)) < 1e-5f);
        Assert.True(capsule.Intersects(new BoundingSphere(new Vector3(0.75f, 0f, 0f), 0.3f)));
        Assert.False(capsule.Intersects(new BoundingSphere(new Vector3(1f, 0f, 0f), 0.2f)));
        Assert.True(capsule.Intersects(new Capsule(new Vector3(0.4f, -1f, 0f), new Vector3(0.4f, 1f, 0f), 0.1f)));
        Assert.False(capsule.Intersects(new Capsule(new Vector3(1.2f, -1f, 0f), new Vector3(1.2f, 1f, 0f), 0.1f)));
    }

    [Fact]
    public void Capsule_RayIntersectionReturnsNearestCylinderAndCapHit()
    {
        Capsule capsule = new(new Vector3(0f, -1f, 0f), new Vector3(0f, 1f, 0f), 1f);
        Assert.True(capsule.TryIntersectRay(new Vector3(-3f, 0f, 0f), Vector3.UnitX, out float cylinderHit));
        Assert.InRange(cylinderHit, 1.9999f, 2.0001f);
        Assert.True(capsule.TryIntersectRay(new Vector3(0f, 3f, 0f), -Vector3.UnitY, out float capHit));
        Assert.InRange(capHit, 0.9999f, 1.0001f);
        Assert.False(capsule.TryIntersectRay(new Vector3(-3f, 2.1f, 0f), Vector3.UnitX, out _));
        Assert.True(new Capsule(Vector3.Zero, Vector3.Zero, 1f)
            .TryIntersectRay(new Vector3(-3f, 0f, 0f), Vector3.UnitX, out float sphereHit));
        Assert.InRange(sphereHit, 1.9999f, 2.0001f);
    }

    [Fact]
    public void GeometryPrimitives_QueriesAllocateNoManagedMemory()
    {
        OrientedBoundingBox box = new(Vector3.Zero, Quaternion.Identity, Vector3.One);
        OrientedBoundingBox other = new(new Vector3(0.5f), Quaternion.Identity, Vector3.One);
        Capsule capsule = new(Vector3.Zero, Vector3.UnitY, 1f);
        Capsule otherCapsule = new(Vector3.UnitX, Vector3.UnitX + Vector3.UnitY, 1f);
        BoundingSphere sphere = new(Vector3.Zero, 1f);
        box.Contains(Vector3.Zero);
        box.Intersects(other);
        capsule.Intersects(otherCapsule);
        _ = GeometryMath.ClosestPointsBetweenSegments(Vector3.Zero, Vector3.One, Vector3.UnitX, Vector3.UnitY, out _, out _);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 32; i++)
        {
            _ = box.Contains(Vector3.Zero);
            _ = box.ClosestPoint(Vector3.One);
            _ = box.Intersects(in sphere);
            _ = box.Intersects(in other);
            _ = box.TryIntersectRay(new Vector3(-2f, 0f, 0f), Vector3.UnitX, out _);
            _ = capsule.Contains(Vector3.Zero);
            _ = capsule.ClosestPoint(Vector3.One);
            _ = capsule.Intersects(in sphere);
            _ = capsule.Intersects(in otherCapsule);
            _ = capsule.TryIntersectRay(new Vector3(-2f, 0f, 0f), Vector3.UnitX, out _);
            _ = GeometryMath.ClosestPointsBetweenSegments(Vector3.Zero, Vector3.One, Vector3.UnitX, Vector3.UnitY, out _, out _);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
