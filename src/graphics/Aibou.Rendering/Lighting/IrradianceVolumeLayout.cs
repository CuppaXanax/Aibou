using System.Numerics;

namespace Aibou.Rendering.Lighting;

/// <summary>
/// Maps 3D irradiance probe grid coordinates and RGB channels onto a 2D RGBA16F atlas texture and computes trilinear interpolation weights.
/// </summary>
public static class IrradianceVolumeLayout
{
    /// <summary>Maximum probe count along the X axis.</summary>
    public const int MaxDimX = 32;

    /// <summary>Maximum probe count along the Y axis.</summary>
    public const int MaxDimY = 16;

    /// <summary>Maximum probe count along the Z axis.</summary>
    public const int MaxDimZ = 32;

    /// <summary>
    /// Computes clamped probe grid dimensions from an <see cref="IrradianceVolumeDesc"/>.
    /// </summary>
    public static (int DimX, int DimY, int DimZ) ComputeDimensions(in IrradianceVolumeDesc desc)
    {
        float spacing = System.Math.Max(0.1f, desc.Spacing);
        Vector3 extent = Vector3.Max(desc.Max - desc.Min, Vector3.One * spacing);

        int dx = System.Math.Clamp((int)MathF.Ceiling(extent.X / spacing) + 1, 2, MaxDimX);
        int dy = System.Math.Clamp((int)MathF.Ceiling(extent.Y / spacing) + 1, 2, MaxDimY);
        int dz = System.Math.Clamp((int)MathF.Ceiling(extent.Z / spacing) + 1, 2, MaxDimZ);
        return (dx, dy, dz);
    }

    /// <summary>
    /// Returns the 2D atlas dimensions (width, height) required to store three RGB SH-L1 texels per probe.
    /// </summary>
    public static (uint Width, uint Height) AtlasSize(int dimX, int dimY, int dimZ) =>
        ((uint)(dimX * 3), (uint)(dimY * dimZ));

    /// <summary>
    /// Encodes a probe coordinate <c>(i, j, k)</c> and RGB channel <c>ch</c> (0..2) into a 2D atlas texel coordinate.
    /// </summary>
    public static (int X, int Y) ProbeTexel(int i, int j, int k, int ch, int dimY) =>
        (i * 3 + ch, k * dimY + j);

    /// <summary>
    /// Decodes a 2D atlas texel coordinate back into a probe coordinate <c>(i, j, k)</c> and RGB channel <c>ch</c>.
    /// </summary>
    public static bool TryDecode(int tx, int ty, int dimX, int dimY, int dimZ, out int i, out int j, out int k, out int ch)
    {
        if (tx < 0 || ty < 0 || dimX <= 0 || dimY <= 0 || dimZ <= 0)
        {
            i = j = k = ch = 0;
            return false;
        }

        i = tx / 3;
        ch = tx - i * 3;
        k = ty / dimY;
        j = ty - k * dimY;

        return i < dimX && j < dimY && k < dimZ && ch < 3;
    }

    /// <summary>
    /// Computes the eight trilinear interpolation weights for a world-space point within the probe grid.
    /// </summary>
    public static void ComputeTrilinearWeights(
        Vector3 worldPos,
        Vector3 origin,
        float invSpacing,
        int dimX,
        int dimY,
        int dimZ,
        Span<float> weights8)
    {
        if (weights8.Length < 8)
        {
            throw new ArgumentException("Destination span must hold at least 8 elements.", nameof(weights8));
        }

        Vector3 g = (worldPos - origin) * invSpacing;
        Vector3 clamped = new(
            System.Math.Clamp(g.X, 0f, dimX - 1.0001f),
            System.Math.Clamp(g.Y, 0f, dimY - 1.0001f),
            System.Math.Clamp(g.Z, 0f, dimZ - 1.0001f));

        float fx = clamped.X - MathF.Floor(clamped.X);
        float fy = clamped.Y - MathF.Floor(clamped.Y);
        float fz = clamped.Z - MathF.Floor(clamped.Z);

        int idx = 0;
        for (int dz = 0; dz < 2; dz++)
        {
            float wz = dz == 0 ? 1.0f - fz : fz;
            for (int dy = 0; dy < 2; dy++)
            {
                float wy = dy == 0 ? 1.0f - fy : fy;
                for (int dx = 0; dx < 2; dx++)
                {
                    float wx = dx == 0 ? 1.0f - fx : fx;
                    weights8[idx++] = wx * wy * wz;
                }
            }
        }
    }
}
