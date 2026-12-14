namespace Aibou.Animation.Rigging.Nodes;

/// <summary>
/// Selects the spline interpolation formulation used by <see cref="SplineIKNode"/>.
/// </summary>
public enum SplineIKCurveKind
{
    /// <summary>Centripetal/uniform Catmull-Rom spline passing directly through all control points.</summary>
    CatmullRom = 0,

    /// <summary>Cubic Bezier curve defined by control points and tangents.</summary>
    CubicBezier = 1,
}
