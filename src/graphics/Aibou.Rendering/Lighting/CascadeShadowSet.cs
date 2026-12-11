using System.Numerics;

namespace Aibou.Rendering.Lighting;

/// <summary>
/// Holds the computed light-space matrices, view-space split distances, and world-space texel sizes for four directional shadow cascades.
/// </summary>
public struct CascadeShadowSet
{
    /// <summary>Light-space view-projection matrix for cascade 0.</summary>
    public Matrix4x4 ViewProj0;

    /// <summary>Light-space view-projection matrix for cascade 1.</summary>
    public Matrix4x4 ViewProj1;

    /// <summary>Light-space view-projection matrix for cascade 2.</summary>
    public Matrix4x4 ViewProj2;

    /// <summary>Light-space view-projection matrix for cascade 3.</summary>
    public Matrix4x4 ViewProj3;

    /// <summary>View-space far split distances for cascades 0 through 3.</summary>
    public Vector4 Splits;

    /// <summary>World-space texel size for each cascade.</summary>
    public Vector4 TexelWorldSizes;

    /// <summary>Light-space view matrix shared across all cascades.</summary>
    public Matrix4x4 LightView;

    /// <summary>Light-space orthographic X/Y min-max bounds for cascade 0 (minX, maxX, minY, maxY).</summary>
    public Vector4 BoundsXY0;

    /// <summary>Light-space orthographic X/Y min-max bounds for cascade 1 (minX, maxX, minY, maxY).</summary>
    public Vector4 BoundsXY1;

    /// <summary>Light-space orthographic X/Y min-max bounds for cascade 2 (minX, maxX, minY, maxY).</summary>
    public Vector4 BoundsXY2;

    /// <summary>Light-space orthographic X/Y min-max bounds for cascade 3 (minX, maxX, minY, maxY).</summary>
    public Vector4 BoundsXY3;

    /// <summary>Light-space far plane Z value (most negative Z in right-handed light view space) per cascade.</summary>
    public Vector4 FarZ;

    /// <summary>
    /// Returns the light-space view-projection matrix for the specified cascade index (0 to 3).
    /// </summary>
    public readonly Matrix4x4 GetViewProj(int index) => index switch
    {
        0 => ViewProj0,
        1 => ViewProj1,
        2 => ViewProj2,
        _ => ViewProj3
    };

    /// <summary>
    /// Returns the light-space XY orthographic bounds for the specified cascade index (0 to 3).
    /// </summary>
    public readonly Vector4 GetBoundsXY(int index) => index switch
    {
        0 => BoundsXY0,
        1 => BoundsXY1,
        2 => BoundsXY2,
        _ => BoundsXY3
    };

    /// <summary>
    /// Returns the light-space far Z bound for the specified cascade index (0 to 3).
    /// </summary>
    public readonly float GetFarZ(int index) => index switch
    {
        0 => FarZ.X,
        1 => FarZ.Y,
        2 => FarZ.Z,
        _ => FarZ.W
    };
}
