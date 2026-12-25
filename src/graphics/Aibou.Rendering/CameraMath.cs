using System.Numerics;

namespace Aibou.Rendering;

/// <summary>
/// Provides projection and camera matrix utilities for multi-view rendering.
/// </summary>
public static class CameraMath
{
    /// <summary>Gets the view-space bounds at a positive linear view depth for the camera's unjittered projection.</summary>
    /// <returns>(minimum X, maximum X, minimum Y, maximum Y).</returns>
    internal static Vector4 GetViewSpaceBoundsAtDepth(in CameraState camera, float viewDepth)
    {
        if (!float.IsFinite(viewDepth) || viewDepth <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(viewDepth), viewDepth, "View depth must be finite and positive.");
        }

        Matrix4x4 projection = GetUnjitteredProjection(camera);
        float x0;
        float x1;
        float y0;
        float y1;
        if (camera.ProjectionType == CameraProjectionType.Orthographic)
        {
            x0 = (-1f - projection.M41) / projection.M11;
            x1 = (1f - projection.M41) / projection.M11;
            y0 = (-1f - projection.M42) / projection.M22;
            y1 = (1f - projection.M42) / projection.M22;
        }
        else
        {
            x0 = (-1f + projection.M31) * viewDepth / projection.M11;
            x1 = (1f + projection.M31) * viewDepth / projection.M11;
            y0 = (-1f + projection.M32) * viewDepth / projection.M22;
            y1 = (1f + projection.M32) * viewDepth / projection.M22;
        }

        return new Vector4(
            MathF.Min(x0, x1), MathF.Max(x0, x1),
            MathF.Min(y0, y1), MathF.Max(y0, y1));
    }

    /// <summary>Gets vertical render pixels per world unit at a positive linear view depth.</summary>
    internal static float GetProjectedPixelsPerWorldUnit(in CameraState camera, float viewDepth)
    {
        if (!float.IsFinite(viewDepth) || viewDepth <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(viewDepth), viewDepth, "View depth must be finite and positive.");
        }

        Matrix4x4 projection = GetUnjitteredProjection(camera);
        float depthScale = camera.ProjectionType == CameraProjectionType.Orthographic ? 1f : viewDepth;
        return MathF.Abs(projection.M22) * camera.ViewportHeight * 0.5f / depthScale;
    }

    /// <summary>Unprojects an NDC point with depth in [0,1] through an inverse projection matrix.</summary>
    internal static Vector3 UnprojectNdc(Vector3 ndc, in Matrix4x4 inverseProjection)
    {
        if (!float.IsFinite(ndc.X) || !float.IsFinite(ndc.Y) || !float.IsFinite(ndc.Z) || ndc.Z < 0f || ndc.Z > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(ndc), ndc, "NDC coordinates must be finite and depth must be in [0,1].");
        }

        Vector4 view = Vector4.Transform(new Vector4(ndc, 1f), inverseProjection);
        if (!float.IsFinite(view.W) || MathF.Abs(view.W) <= 1e-8f)
        {
            throw new ArgumentOutOfRangeException(nameof(inverseProjection), "The inverse projection maps the NDC point to an invalid homogeneous coordinate.");
        }

        return new Vector3(view.X, view.Y, view.Z) / view.W;
    }

    private static Matrix4x4 GetUnjitteredProjection(in CameraState camera)
    {
        if (camera.UnjitteredProjectionMatrix != default)
        {
            return camera.UnjitteredProjectionMatrix;
        }

        float aspect = camera.ViewportHeight > 0
            ? (float)camera.ViewportWidth / camera.ViewportHeight
            : 16f / 9f;
        return camera.CreateProjectionMatrix(aspect);
    }

    /// <summary>
    /// Modifies a right-handed, row-vector perspective projection matrix with depth range [0, 1] so that its near clip plane
    /// aligns with <paramref name="viewSpaceClipPlane"/>.
    /// </summary>
    /// <param name="proj">The source perspective projection matrix produced by <see cref="Matrix4x4.CreatePerspectiveFieldOfView"/>.</param>
    /// <param name="viewSpaceClipPlane">
    /// The clip plane <c>(Nx, Ny, Nz, D)</c> in view space, oriented so visible points satisfy <c>dot(plane, P_view) &gt;= 0</c>.
    /// </param>
    /// <returns>An oblique projection matrix that maps points on <paramref name="viewSpaceClipPlane"/> to NDC <c>z = 0</c>.</returns>
    public static Matrix4x4 CreateObliqueProjection(in Matrix4x4 proj, Vector4 viewSpaceClipPlane)
    {
        if (MathF.Abs(proj.M34) <= 1e-6f)
        {
            throw new NotSupportedException("Oblique clipping currently requires a perspective projection.");
        }

        if (!Matrix4x4.Invert(proj, out Matrix4x4 invProj))
        {
            return proj;
        }

        // Corner of the frustum far plane (z_ndc = 1, w = 1) farthest along the clip plane normal.
        var clipCorner = new Vector4(
            MathF.Sign(viewSpaceClipPlane.X),
            MathF.Sign(viewSpaceClipPlane.Y),
            1.0f,
            1.0f);

        Vector4 viewCorner = Vector4.Transform(clipCorner, invProj);
        float dot = Vector4.Dot(viewSpaceClipPlane, viewCorner);
        if (MathF.Abs(dot) < 1e-6f)
        {
            return proj;
        }

        // Scale the clip plane so that viewCorner remains on the far plane (z_clip = w_clip = 1)
        // while points on the clip plane map to z_clip = 0 (z_ndc = 0).
        Vector4 scaled = viewSpaceClipPlane * (1.0f / dot);

        Matrix4x4 result = proj;
        result.M13 = scaled.X;
        result.M23 = scaled.Y;
        result.M33 = scaled.Z;
        result.M43 = scaled.W;
        return result;
    }

    /// <summary>
    /// Computes the deterministic 16-sample Halton(2, 3) sub-pixel camera jitter offset in pixel units within <c>[-0.5, 0.5)</c>.
    /// </summary>
    /// <param name="frameIndex">Zero-based frame index; wraps deterministically every 16 frames.</param>
    /// <returns>Sub-pixel offset in <c>[-0.5, 0.5)</c> along X and Y.</returns>
    public static Vector2 ComputeHaltonJitter(ulong frameIndex)
    {
        uint sampleIndex = (uint)(frameIndex % 16UL) + 1u;
        return new Vector2(Halton(sampleIndex, 2u) - 0.5f, Halton(sampleIndex, 3u) - 0.5f);
    }

    private static float Halton(uint index, uint radix)
    {
        float f = 1.0f;
        float r = 0.0f;
        while (index > 0u)
        {
            f /= radix;
            r += f * (index % radix);
            index /= radix;
        }
        return r;
    }
}
