using System.Numerics;

namespace Aibou.Vfx;

/// <summary>Opt-in CPU inspection without a renderer dependency or GPU readback.</summary>
public static class VfxDebugView
{
    /// <summary>Draw an XY slice to tightly packed RGBA8. Signed XYZ maps to RGB; particle markers fade from white to orange with age.</summary>
    public static void DrawSlice(VfxVectorGrid grid, int z, float range, ReadOnlySpan<VfxParticle> particles,
        Span<byte> rgba, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 2);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 2);
        if ((uint)z >= (uint)grid.Depth)
        {
            throw new ArgumentOutOfRangeException(nameof(z));
        }
        if (!float.IsFinite(range) || range <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(range));
        }
        if (rgba.Length < checked(width * height * 4))
        {
            throw new ArgumentException("Insufficient RGBA8 storage.", nameof(rgba));
        }

        for (int row = 0; row < height; row++)
        {
            float y = (height - 1 - row) / (float)(height - 1) * (grid.Height - 1);
            for (int col = 0; col < width; col++)
            {
                float x = col / (float)(width - 1) * (grid.Width - 1);
                Vector3 value = grid.SampleLocal(new Vector3(x, y, z)) / range;
                int pixel = (row * width + col) * 4;
                rgba[pixel] = Channel(value.X);
                rgba[pixel + 1] = Channel(value.Y);
                rgba[pixel + 2] = Channel(value.Z);
                rgba[pixel + 3] = 255;
            }
        }

        foreach (ref readonly var particle in particles)
        {
            if (particle.Alive == 0)
            {
                continue;
            }
            Vector3 p = (particle.Position - grid.Origin) / grid.Spacing;
            if (!(p.X >= 0 && p.X <= grid.Width - 1 && p.Y >= 0 && p.Y <= grid.Height - 1) ||
                (grid.Depth > 1 && MathF.Floor(p.Z + 0.5f) != z))
            {
                continue;
            }
            int x = (int)MathF.Round(p.X / Math.Max(1, grid.Width - 1) * (width - 1));
            int y = height - 1 - (int)MathF.Round(p.Y / Math.Max(1, grid.Height - 1) * (height - 1));
            float age = particle.NormalizedAge;
            for (int j = Math.Max(0, y - 1); j <= Math.Min(height - 1, y + 1); j++)
            {
                for (int i = Math.Max(0, x - 1); i <= Math.Min(width - 1, x + 1); i++)
                {
                    int pixel = (j * width + i) * 4;
                    rgba[pixel] = 255;
                    rgba[pixel + 1] = (byte)(255 - age * 150);
                    rgba[pixel + 2] = (byte)(255 - age * 255);
                }
            }
        }
    }

    private static byte Channel(float value) => (byte)(Math.Clamp(value, -1f, 1f) * 96f + 96f);
}
