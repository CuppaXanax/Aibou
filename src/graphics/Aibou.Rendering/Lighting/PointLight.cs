using System.Numerics;

namespace Aibou.Rendering;

/// <summary>
/// Describes an unshadowed omnidirectional point light evaluated during forward shading.
/// </summary>
public struct PointLight
{
    public Vector3 Position;
    public float Range;
    public Vector3 Color;
    public float Intensity;

    /// <summary>
    /// Creates a point light with the specified position, range, color, and luminous intensity.
    /// </summary>
    public static PointLight Create(Vector3 position, float range, Vector3 color, float intensity = 1.0f) => new()
    {
        Position = position,
        Range = range,
        Color = color,
        Intensity = intensity
    };
}
