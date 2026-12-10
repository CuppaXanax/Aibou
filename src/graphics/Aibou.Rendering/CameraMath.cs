using System.Numerics;

namespace Aibou.Rendering;

/// <summary>
/// Provides projection and camera matrix utilities for multi-view rendering.
/// </summary>
public static class CameraMath
{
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
        if (!Matrix4x4.Invert(proj, out Matrix4x4 invProj))
            return proj;

        // Corner of the frustum far plane (z_ndc = 1, w = 1) farthest along the clip plane normal.
        var clipCorner = new Vector4(
            MathF.Sign(viewSpaceClipPlane.X),
            MathF.Sign(viewSpaceClipPlane.Y),
            1.0f,
            1.0f);

        Vector4 viewCorner = Vector4.Transform(clipCorner, invProj);
        float dot = Vector4.Dot(viewSpaceClipPlane, viewCorner);
        if (MathF.Abs(dot) < 1e-6f)
            return proj;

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
}
