namespace Aibou.Rendering.Rays;

/// <summary>A posed triangle retaining its source instance and mesh-local primitive identifiers.</summary>
public readonly record struct RayTriangle(
    uint InstanceId,
    uint PrimitiveIndex,
    RayVertex A,
    RayVertex B,
    RayVertex C,
    RaySurface Surface)
{
    /// <summary>Validates inputs without rejecting collapsed triangles in an animated pose.</summary>
    public void Validate()
    {
        if (!A.IsFinite || !B.IsFinite || !C.IsFinite)
        {
            throw new ArgumentException("Ray vertices must be finite.");
        }

        if (!(Surface.Alpha is >= 0f and <= 1f && Surface.AlphaCutoff is >= 0f and <= 1f))
        {
            throw new ArgumentException("Ray surface alpha and cutoff must be in [0, 1].");
        }
    }
}
