using System.Numerics;

namespace Aibou.Rendering;

/// <summary>
/// Describes an unshadowed directional cone spot light evaluated during forward shading.
/// </summary>
public struct SpotLight
{
    public Vector3 Position;
    public float Range;
    public Vector3 Direction;
    public float InnerCosAngle;
    public Vector3 Color;
    public float Intensity;
    public float OuterCosAngle;

    /// <summary>
    /// Creates a spot light with the specified position, direction, range, cone angles in radians, color, and intensity.
    /// </summary>
    public static SpotLight Create(
        Vector3 position,
        Vector3 direction,
        float range,
        float innerAngleRadians,
        float outerAngleRadians,
        Vector3 color,
        float intensity = 1.0f) => new()
    {
        Position = position,
        Range = range,
        Direction = Vector3.Normalize(direction),
        InnerCosAngle = MathF.Cos(innerAngleRadians),
        OuterCosAngle = MathF.Cos(outerAngleRadians),
        Color = color,
        Intensity = intensity
    };
}
