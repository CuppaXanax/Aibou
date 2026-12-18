using System.Numerics;

namespace Aibou.Core.Math;

/// <summary>Defines an oriented box using its center, rotation, and non-negative half extents.</summary>
public readonly record struct OrientedBoundingBox(Vector3 Center, Quaternion Orientation, Vector3 HalfExtents)
{
    private const float CrossAxisEpsilon = 1e-5f;

    /// <summary>Creates an oriented box enclosing <paramref name="localBox"/> after an affine transformation.</summary>
    public static OrientedBoundingBox FromMatrix(in BoundingBox localBox, in Matrix4x4 worldMatrix)
    {
        if (!Matrix4x4.Decompose(worldMatrix, out Vector3 scale, out Quaternion orientation, out _))
        {
            Vector3 localExtents = Vector3.Abs(localBox.Extents);
            Vector3 worldExtents = new(
                (localExtents.X * MathF.Abs(worldMatrix.M11)) +
                (localExtents.Y * MathF.Abs(worldMatrix.M21)) +
                (localExtents.Z * MathF.Abs(worldMatrix.M31)),
                (localExtents.X * MathF.Abs(worldMatrix.M12)) +
                (localExtents.Y * MathF.Abs(worldMatrix.M22)) +
                (localExtents.Z * MathF.Abs(worldMatrix.M32)),
                (localExtents.X * MathF.Abs(worldMatrix.M13)) +
                (localExtents.Y * MathF.Abs(worldMatrix.M23)) +
                (localExtents.Z * MathF.Abs(worldMatrix.M33)));
            return new OrientedBoundingBox(
                Vector3.Transform(localBox.Center, worldMatrix),
                Quaternion.Identity,
                worldExtents);
        }

        return new OrientedBoundingBox(
            Vector3.Transform(localBox.Center, worldMatrix),
            orientation,
            Vector3.Abs(localBox.Extents * scale));
    }

    /// <summary>Gets the three normalized world-space box axes.</summary>
    public void GetAxes(out Vector3 axisX, out Vector3 axisY, out Vector3 axisZ)
    {
        Quaternion orientation = NormalizeOrientation(Orientation);
        axisX = Vector3.Transform(Vector3.UnitX, orientation);
        axisY = Vector3.Transform(Vector3.UnitY, orientation);
        axisZ = Vector3.Transform(Vector3.UnitZ, orientation);
    }

    /// <summary>Determines whether <paramref name="point"/> lies inside or on the box.</summary>
    public bool Contains(Vector3 point)
    {
        Vector3 local = ToLocal(point);
        Vector3 extents = Vector3.Abs(HalfExtents);
        return MathF.Abs(local.X) <= extents.X &&
               MathF.Abs(local.Y) <= extents.Y &&
               MathF.Abs(local.Z) <= extents.Z;
    }

    /// <summary>Returns the closest point in or on the box to <paramref name="point"/>.</summary>
    public Vector3 ClosestPoint(Vector3 point)
    {
        Vector3 local = ToLocal(point);
        Vector3 extents = Vector3.Abs(HalfExtents);
        local = Vector3.Clamp(local, -extents, extents);
        return ToWorld(local);
    }

    /// <summary>Determines whether this box intersects <paramref name="sphere"/>.</summary>
    public bool Intersects(in BoundingSphere sphere)
    {
        float radius = MathF.Max(0f, sphere.Radius);
        return Vector3.DistanceSquared(ClosestPoint(sphere.Center), sphere.Center) <= radius * radius;
    }

    /// <summary>Determines whether this box intersects <paramref name="other"/> using all 15 SAT axes.</summary>
    public bool Intersects(in OrientedBoundingBox other)
    {
        GetAxes(out Vector3 a0, out Vector3 a1, out Vector3 a2);
        other.GetAxes(out Vector3 b0, out Vector3 b1, out Vector3 b2);
        Vector3 ea = Vector3.Abs(HalfExtents);
        Vector3 eb = Vector3.Abs(other.HalfExtents);
        Vector3 delta = other.Center - Center;
        Vector3 t = new(Vector3.Dot(delta, a0), Vector3.Dot(delta, a1), Vector3.Dot(delta, a2));

        float r00 = Vector3.Dot(a0, b0);
        float r01 = Vector3.Dot(a0, b1);
        float r02 = Vector3.Dot(a0, b2);
        float r10 = Vector3.Dot(a1, b0);
        float r11 = Vector3.Dot(a1, b1);
        float r12 = Vector3.Dot(a1, b2);
        float r20 = Vector3.Dot(a2, b0);
        float r21 = Vector3.Dot(a2, b1);
        float r22 = Vector3.Dot(a2, b2);

        float ar00 = MathF.Abs(r00) + CrossAxisEpsilon;
        float ar01 = MathF.Abs(r01) + CrossAxisEpsilon;
        float ar02 = MathF.Abs(r02) + CrossAxisEpsilon;
        float ar10 = MathF.Abs(r10) + CrossAxisEpsilon;
        float ar11 = MathF.Abs(r11) + CrossAxisEpsilon;
        float ar12 = MathF.Abs(r12) + CrossAxisEpsilon;
        float ar20 = MathF.Abs(r20) + CrossAxisEpsilon;
        float ar21 = MathF.Abs(r21) + CrossAxisEpsilon;
        float ar22 = MathF.Abs(r22) + CrossAxisEpsilon;

        if (MathF.Abs(t.X) > ea.X + (eb.X * ar00) + (eb.Y * ar01) + (eb.Z * ar02))
        {
            return false;
        }

        if (MathF.Abs(t.Y) > ea.Y + (eb.X * ar10) + (eb.Y * ar11) + (eb.Z * ar12))
        {
            return false;
        }

        if (MathF.Abs(t.Z) > ea.Z + (eb.X * ar20) + (eb.Y * ar21) + (eb.Z * ar22))
        {
            return false;
        }

        float t0 = (t.X * r00) + (t.Y * r10) + (t.Z * r20);
        float t1 = (t.X * r01) + (t.Y * r11) + (t.Z * r21);
        float t2 = (t.X * r02) + (t.Y * r12) + (t.Z * r22);
        if (MathF.Abs(t0) > eb.X + (ea.X * ar00) + (ea.Y * ar10) + (ea.Z * ar20))
        {
            return false;
        }

        if (MathF.Abs(t1) > eb.Y + (ea.X * ar01) + (ea.Y * ar11) + (ea.Z * ar21))
        {
            return false;
        }

        if (MathF.Abs(t2) > eb.Z + (ea.X * ar02) + (ea.Y * ar12) + (ea.Z * ar22))
        {
            return false;
        }

        float ra = (ea.Y * ar20) + (ea.Z * ar10);
        float rb = (eb.Y * ar02) + (eb.Z * ar01);
        if (MathF.Abs((t.Z * r10) - (t.Y * r20)) > ra + rb)
        {
            return false;
        }

        ra = (ea.Y * ar21) + (ea.Z * ar11);
        rb = (eb.X * ar02) + (eb.Z * ar00);
        if (MathF.Abs((t.Z * r11) - (t.Y * r21)) > ra + rb)
        {
            return false;
        }

        ra = (ea.Y * ar22) + (ea.Z * ar12);
        rb = (eb.X * ar01) + (eb.Y * ar00);
        if (MathF.Abs((t.Z * r12) - (t.Y * r22)) > ra + rb)
        {
            return false;
        }

        ra = (ea.X * ar20) + (ea.Z * ar00);
        rb = (eb.Y * ar12) + (eb.Z * ar11);
        if (MathF.Abs((t.X * r20) - (t.Z * r00)) > ra + rb)
        {
            return false;
        }

        ra = (ea.X * ar21) + (ea.Z * ar01);
        rb = (eb.X * ar12) + (eb.Z * ar10);
        if (MathF.Abs((t.X * r21) - (t.Z * r01)) > ra + rb)
        {
            return false;
        }

        ra = (ea.X * ar22) + (ea.Z * ar02);
        rb = (eb.X * ar11) + (eb.Y * ar10);
        if (MathF.Abs((t.X * r22) - (t.Z * r02)) > ra + rb)
        {
            return false;
        }

        ra = (ea.X * ar10) + (ea.Y * ar00);
        rb = (eb.Y * ar22) + (eb.Z * ar21);
        if (MathF.Abs((t.Y * r00) - (t.X * r10)) > ra + rb)
        {
            return false;
        }

        ra = (ea.X * ar11) + (ea.Y * ar01);
        rb = (eb.X * ar22) + (eb.Z * ar20);
        if (MathF.Abs((t.Y * r01) - (t.X * r11)) > ra + rb)
        {
            return false;
        }

        ra = (ea.X * ar12) + (ea.Y * ar02);
        rb = (eb.X * ar21) + (eb.Y * ar20);
        return MathF.Abs((t.Y * r02) - (t.X * r12)) <= ra + rb;
    }

    /// <summary>Intersects a forward ray with the box using a local-space slab test.</summary>
    public bool TryIntersectRay(Vector3 rayOrigin, Vector3 rayDirection, out float distance)
    {
        Quaternion inverse = Quaternion.Conjugate(NormalizeOrientation(Orientation));
        Vector3 origin = Vector3.Transform(rayOrigin - Center, inverse);
        Vector3 direction = Vector3.Transform(rayDirection, inverse);
        Vector3 extents = Vector3.Abs(HalfExtents);
        BoundingBox localBox = new(-extents, extents);
        return GeometryMath.TryIntersectRayBox(origin, direction, in localBox, out distance, out _);
    }

    private Vector3 ToLocal(Vector3 point) =>
        Vector3.Transform(point - Center, Quaternion.Conjugate(NormalizeOrientation(Orientation)));

    private Vector3 ToWorld(Vector3 point) =>
        Center + Vector3.Transform(point, NormalizeOrientation(Orientation));

    private static Quaternion NormalizeOrientation(Quaternion orientation)
    {
        float lengthSquared = orientation.LengthSquared();
        return lengthSquared > 1e-12f && float.IsFinite(lengthSquared)
            ? Quaternion.Normalize(orientation)
            : Quaternion.Identity;
    }
}
