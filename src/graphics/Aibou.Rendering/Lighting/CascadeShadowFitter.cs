using System.Numerics;

namespace Aibou.Rendering.Lighting;

/// <summary>
/// Computes view-frustum-fitted, texel-snapped orthographic projection matrices for four directional cascaded shadow maps.
/// </summary>
public static class CascadeShadowFitter
{
    /// <summary>
    /// Fits four cascaded shadow frustums to the unjittered camera frustum, snapping each orthographic window to light-space texel increments.
    /// </summary>
    public static void Fit(
        in CameraState cam,
        Vector3 lightDir,
        float shadowDistance,
        float lambda,
        float casterExt,
        uint res,
        out CascadeShadowSet result)
    {
        float near = System.Math.Max(0.01f, cam.NearPlane);
        float far = System.Math.Max(near + 0.1f, System.Math.Min(cam.FarPlane, shadowDistance));
        float lam = System.Math.Clamp(lambda, 0f, 1f);
        uint resolution = System.Math.Max(16u, res);

        Vector3 dir = lightDir.LengthSquared() > 1e-8f ? Vector3.Normalize(lightDir) : Vector3.Normalize(new Vector3(-0.55f, -0.8f, -0.45f));
        Vector3 up = MathF.Abs(dir.Y) > 0.99f ? Vector3.UnitZ : Vector3.UnitY;
        Matrix4x4 lightView = Matrix4x4.CreateLookAt(Vector3.Zero, dir, up);

        Matrix4x4 view = cam.ViewMatrix;
        if (view == default)
        {
            view = Matrix4x4.CreateLookAt(cam.Position, cam.Target, cam.Up == default ? Vector3.UnitY : cam.Up);
        }
        Matrix4x4.Invert(view, out Matrix4x4 invView);

        // Practical split distances (i = 0..4)
        float d0 = near;
        float d1 = ComputeSplit(near, far, lam, 0.25f);
        float d2 = ComputeSplit(near, far, lam, 0.50f);
        float d3 = ComputeSplit(near, far, lam, 0.75f);
        float d4 = far;

        result = default;
        result.Splits = new Vector4(d1, d2, d3, d4);
        result.LightView = lightView;

        FitSlice(in cam, d0, d1, in invView, in lightView, casterExt, resolution,
            out result.ViewProj0, out float texel0, out result.BoundsXY0, out float farZ0);
        FitSlice(in cam, d1, d2, in invView, in lightView, casterExt, resolution,
            out result.ViewProj1, out float texel1, out result.BoundsXY1, out float farZ1);
        FitSlice(in cam, d2, d3, in invView, in lightView, casterExt, resolution,
            out result.ViewProj2, out float texel2, out result.BoundsXY2, out float farZ2);
        FitSlice(in cam, d3, d4, in invView, in lightView, casterExt, resolution,
            out result.ViewProj3, out float texel3, out result.BoundsXY3, out float farZ3);

        result.TexelWorldSizes = new Vector4(texel0, texel1, texel2, texel3);
        result.FarZ = new Vector4(farZ0, farZ1, farZ2, farZ3);
    }

    private static float ComputeSplit(float near, float far, float lambda, float fraction)
    {
        float logSplit = near * MathF.Pow(far / near, fraction);
        float linSplit = near + (far - near) * fraction;
        return lambda * logSplit + (1f - lambda) * linSplit;
    }

    private static void FitSlice(
        in CameraState camera,
        float sliceNear,
        float sliceFar,
        in Matrix4x4 invView,
        in Matrix4x4 lightView,
        float casterExt,
        uint res,
        out Matrix4x4 lightViewProj,
        out float texelWorldSize,
        out Vector4 boundsXY,
        out float farZ)
    {
        // Compute bounding sphere center and radius strictly in view space so radius is invariant under camera rotation/translation
        float midZ = 0.5f * (sliceNear + sliceFar);
        float halfDepth = 0.5f * (sliceFar - sliceNear);
        Vector4 nearBounds = CameraMath.GetViewSpaceBoundsAtDepth(in camera, sliceNear);
        Vector4 farBounds = CameraMath.GetViewSpaceBoundsAtDepth(in camera, sliceFar);
        float centerX = (nearBounds.X + nearBounds.Y + farBounds.X + farBounds.Y) * 0.25f;
        float centerY = (nearBounds.Z + nearBounds.W + farBounds.Z + farBounds.W) * 0.25f;
        float maxHorizontalSq = 0f;
        IncludeCornerDistance(nearBounds, centerX, centerY, ref maxHorizontalSq);
        IncludeCornerDistance(farBounds, centerX, centerY, ref maxHorizontalSq);
        float maxDist = MathF.Sqrt(maxHorizontalSq + halfDepth * halfDepth);

        // Inflate slightly for 2-texel guard band + up to 1-texel snapping offset, then quantize to 1/16 world unit
        float guardScale = res > 16u ? res / (res - 8.0f) : 1.5f;
        float radius = MathF.Ceiling(maxDist * guardScale * 16.0f) / 16.0f;

        Vector3 centerView = new(centerX, centerY, -midZ);
        Vector3 centerWorld = Vector3.Transform(centerView, invView);
        Vector3 c = Vector3.Transform(centerWorld, lightView);

        texelWorldSize = (2.0f * radius) / res;
        float invTexel = res / (2.0f * radius);
        c.X = MathF.Floor(c.X * invTexel) * texelWorldSize;
        c.Y = MathF.Floor(c.Y * invTexel) * texelWorldSize;

        float minX = c.X - radius;
        float maxX = c.X + radius;
        float minY = c.Y - radius;
        float maxY = c.Y + radius;
        float zNear = -(c.Z + radius + casterExt);
        float zFar = -(c.Z - radius);

        Matrix4x4 proj = Matrix4x4.CreateOrthographicOffCenter(minX, maxX, minY, maxY, zNear, zFar);
        lightViewProj = lightView * proj;
        boundsXY = new Vector4(minX, maxX, minY, maxY);
        farZ = c.Z - radius;
    }

    private static void IncludeCornerDistance(Vector4 bounds, float centerX, float centerY, ref float maxDistanceSquared)
    {
        float dx = System.Math.Max(MathF.Abs(bounds.X - centerX), MathF.Abs(bounds.Y - centerX));
        float dy = System.Math.Max(MathF.Abs(bounds.Z - centerY), MathF.Abs(bounds.W - centerY));
        maxDistanceSquared = System.Math.Max(maxDistanceSquared, dx * dx + dy * dy);
    }
}
