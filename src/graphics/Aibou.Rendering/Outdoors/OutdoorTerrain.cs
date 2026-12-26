using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.Rendering.Outdoors;

/// <summary>Creates meshes for outdoor terrain tiles.</summary>
public static class OutdoorTerrain
{
    /// <summary>Creates a regularly sampled terrain tile.</summary>
    /// <param name="x">The tile's global minimum X coordinate.</param>
    /// <param name="z">The tile's global minimum Z coordinate.</param>
    /// <param name="size">The tile width and depth.</param>
    /// <param name="segments">The number of subdivisions along each tile edge.</param>
    /// <param name="height">A height function sampled with global double-precision XZ coordinates.</param>
    /// <returns>A terrain mesh with tile-local XZ positions and absolute heights.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate, size, or segment count is invalid.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="height"/> is null.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="height"/> returns a non-finite height.</exception>
    public static AibouMesh CreateTile(
        double x,
        double z,
        float size,
        int segments,
        Func<double, double, float> height)
    {
        ArgumentNullException.ThrowIfNull(height);
        if (!double.IsFinite(x))
        {
            throw new ArgumentOutOfRangeException(nameof(x), "The tile coordinate must be finite.");
        }
        if (!double.IsFinite(z))
        {
            throw new ArgumentOutOfRangeException(nameof(z), "The tile coordinate must be finite.");
        }
        if (!(float.IsFinite(size) && size > 0f))
        {
            throw new ArgumentOutOfRangeException(nameof(size), "The tile size must be finite and positive.");
        }
        if (segments <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(segments), "The segment count must be positive.");
        }

        double tileSize = size;
        double endX = x + tileSize;
        double endZ = z + tileSize;
        double spacing = tileSize / segments;
        if (!double.IsFinite(endX) || !double.IsFinite(endZ) ||
            !double.IsFinite(x - spacing) || !double.IsFinite(endX + spacing) ||
            !double.IsFinite(z - spacing) || !double.IsFinite(endZ + spacing))
        {
            throw new ArgumentOutOfRangeException(nameof(x), "The tile and its normal samples must have finite coordinates.");
        }

        long cellCount = (long)segments * segments;
        long vertexCountLong = ((long)segments + 1) * ((long)segments + 1);
        if (vertexCountLong > int.MaxValue || cellCount > int.MaxValue / 6)
        {
            throw new ArgumentOutOfRangeException(nameof(segments), "The requested tile is too large.");
        }
        long indexCountLong = cellCount * 6;

        int side = segments + 1;
        AibouVertex[] vertices = new AibouVertex[(int)vertexCountLong];
        uint[] indices = new uint[(int)indexCountLong];
        BoundingBox bounds = BoundingBox.Empty;

        for (int row = 0; row < side; row++)
        {
            double localZ = row == segments ? tileSize : tileSize * row / segments;
            double globalZ = z + localZ;
            for (int column = 0; column < side; column++)
            {
                double localX = column == segments ? tileSize : tileSize * column / segments;
                double globalX = x + localX;
                float y = SampleHeight(height, globalX, globalZ);
                double slopeX =
                    ((double)SampleHeight(height, globalX + spacing, globalZ) -
                     SampleHeight(height, globalX - spacing, globalZ)) / (2d * spacing);
                double slopeZ =
                    ((double)SampleHeight(height, globalX, globalZ + spacing) -
                     SampleHeight(height, globalX, globalZ - spacing)) / (2d * spacing);

                Vector3 normal = Normalize(-slopeX, 1d, -slopeZ);
                Vector3 tangent = Normalize(1d, slopeX, 0d);
                Vector3 position = new((float)localX, y, (float)localZ);
                vertices[row * side + column] = new AibouVertex
                {
                    Position = position,
                    Normal = normal,
                    TexCoord = new Vector2((float)column / segments, (float)row / segments),
                    Tangent = new Vector4(tangent, -1f)
                };
                bounds.Encapsulate(position);
            }
        }

        int index = 0;
        for (int row = 0; row < segments; row++)
        {
            for (int column = 0; column < segments; column++)
            {
                uint a = (uint)(row * side + column);
                uint b = a + 1;
                uint c = a + (uint)side;
                uint d = c + 1;
                indices[index++] = a;
                indices[index++] = c;
                indices[index++] = b;
                indices[index++] = b;
                indices[index++] = c;
                indices[index++] = d;
            }
        }

        return new AibouMesh
        {
            Name = "Outdoor Terrain Tile",
            Vertices = vertices,
            Indices = indices,
            Lods = [new MeshLod { IndexCount = (uint)indices.Length }],
            Bounds = bounds
        };
    }

    internal static float SampleHeight(Func<double, double, float> height, double x, double z)
    {
        float sample = height(x, z);
        if (!float.IsFinite(sample))
        {
            throw new InvalidOperationException("The terrain height function returned a non-finite value.");
        }
        return sample;
    }

    internal static Vector3 Normalize(double x, double y, double z)
    {
        double scale = System.Math.Max(System.Math.Abs(x), System.Math.Max(System.Math.Abs(y), System.Math.Abs(z)));
        x /= scale;
        y /= scale;
        z /= scale;
        double length = System.Math.Sqrt(x * x + y * y + z * z);
        return new Vector3((float)(x / length), (float)(y / length), (float)(z / length));
    }
}
