using System.Numerics;

namespace Aibou.Rendering;

internal readonly struct FrustumPlanes
{
    private readonly Vector4 _left;
    private readonly Vector4 _right;
    private readonly Vector4 _bottom;
    private readonly Vector4 _top;
    private readonly Vector4 _near;
    private readonly Vector4 _far;

    private FrustumPlanes(Vector4 left, Vector4 right, Vector4 bottom, Vector4 top, Vector4 near, Vector4 far)
    {
        _left = Normalize(left);
        _right = Normalize(right);
        _bottom = Normalize(bottom);
        _top = Normalize(top);
        _near = Normalize(near);
        _far = Normalize(far);
    }

    public static FrustumPlanes FromViewProjection(in Matrix4x4 viewProj)
        => FromViewProjection(in viewProj, Vector2.Zero);

    public static FrustumPlanes FromViewProjection(in Matrix4x4 viewProj, Vector2 ndcMargin)
    {
        Vector4 x = new(viewProj.M11, viewProj.M21, viewProj.M31, viewProj.M41);
        Vector4 y = new(viewProj.M12, viewProj.M22, viewProj.M32, viewProj.M42);
        Vector4 z = new(viewProj.M13, viewProj.M23, viewProj.M33, viewProj.M43);
        Vector4 w = new(viewProj.M14, viewProj.M24, viewProj.M34, viewProj.M44);
        return new FrustumPlanes(
            w * (1f + ndcMargin.X) + x,
            w * (1f + ndcMargin.X) - x,
            w * (1f + ndcMargin.Y) + y,
            w * (1f + ndcMargin.Y) - y,
            z,
            w - z);
    }

    public bool IntersectsSphere(Vector3 center, float radius) =>
        Inside(_left, center, radius) && Inside(_right, center, radius) &&
        Inside(_bottom, center, radius) && Inside(_top, center, radius) &&
        Inside(_near, center, radius) && Inside(_far, center, radius);

    private static Vector4 Normalize(Vector4 plane)
    {
        float length = new Vector3(plane.X, plane.Y, plane.Z).Length();
        return length > 0f ? plane / length : Vector4.Zero;
    }

    private static bool Inside(Vector4 plane, Vector3 center, float radius) =>
        plane.X * center.X + plane.Y * center.Y + plane.Z * center.Z + plane.W >= -radius;
}
