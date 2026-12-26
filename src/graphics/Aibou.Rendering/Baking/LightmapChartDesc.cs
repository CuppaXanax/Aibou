using System.Numerics;

namespace Aibou.Rendering.Baking;

/// <summary>UV2 lightmap chart layout describing how scene triangles map onto a 2D baked lightmap.</summary>
public readonly record struct LightmapChartDesc(
    int Width,
    int Height,
    Vector2[] TriangleUvs)
{
    /// <summary>Validates chart dimensions and UV array length against the target triangle count.</summary>
    public void Validate(int triangleCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Height);
        ArgumentNullException.ThrowIfNull(TriangleUvs);
        if (TriangleUvs.Length != checked(triangleCount * 3))
        {
            throw new ArgumentException(
                $"Expected {checked(triangleCount * 3)} chart UVs for {triangleCount} triangles, got {TriangleUvs.Length}.",
                nameof(triangleCount));
        }
    }
}
