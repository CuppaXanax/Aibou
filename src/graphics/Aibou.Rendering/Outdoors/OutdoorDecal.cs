using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.Rendering.Outdoors;

/// <summary>Creates meshes for textured patches conforming to outdoor terrain.</summary>
public static class OutdoorDecal
{
    /// <summary>Creates a tessellated terrain patch centered at a world-space XZ position.</summary>
    /// <param name="x">The world-space center X coordinate.</param>
    /// <param name="z">The world-space center Z coordinate.</param>
    /// <param name="extent">The patch width along local X and local Z.</param>
    /// <param name="radians">The patch rotation in radians in the XZ plane.</param>
    /// <param name="segments">The number of subdivisions along each patch axis.</param>
    /// <param name="height">Returns terrain height for a world-space XZ position.</param>
    /// <param name="bias">The offset above terrain applied to each vertex.</param>
    /// <returns>A local-XZ mesh with absolute vertex heights.</returns>
    public static AibouMesh CreatePatch(
        double x,
        double z,
        Vector2 extent,
        float radians,
        int segments,
        Func<double, double, float> height,
        float bias = 0.015f)
    {
        ArgumentNullException.ThrowIfNull(height);
        if (!double.IsFinite(x))
        {
            throw new ArgumentOutOfRangeException(nameof(x));
        }
        if (!double.IsFinite(z))
        {
            throw new ArgumentOutOfRangeException(nameof(z));
        }
        if (!float.IsFinite(extent.X) || extent.X <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(extent));
        }
        if (!float.IsFinite(extent.Y) || extent.Y <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(extent));
        }
        if (!float.IsFinite(radians))
        {
            throw new ArgumentOutOfRangeException(nameof(radians));
        }
        ArgumentOutOfRangeException.ThrowIfLessThan(segments, 1);
        if (!float.IsFinite(bias))
        {
            throw new ArgumentOutOfRangeException(nameof(bias));
        }

        int side = checked(segments + 1);
        int vertexCount = checked(side * side);
        int indexCount = checked(segments * segments * 6);
        var vertices = new AibouVertex[vertexCount];
        var indices = new uint[indexCount];
        var bounds = BoundingBox.Empty;
        double cos = System.Math.Cos(radians);
        double sin = System.Math.Sin(radians);
        double halfX = extent.X * 0.5d;
        double halfZ = extent.Y * 0.5d;
        double stepX = (double)extent.X / segments;
        double stepZ = (double)extent.Y / segments;
        double derivativeStep = System.Math.Max(System.Math.Min(stepX, stepZ) * 0.5d, 1e-4d);

        for (int iz = 0; iz <= segments; iz++)
        {
            double localZ = -halfZ + iz * stepZ;
            double v = (double)iz / segments;
            for (int ix = 0; ix <= segments; ix++)
            {
                double localX = -halfX + ix * stepX;
                double worldX = x + localX * cos - localZ * sin;
                double worldZ = z + localX * sin + localZ * cos;
                float groundY = height(worldX, worldZ);
                if (!float.IsFinite(groundY + bias))
                {
                    throw new ArgumentException("The height function must return finite values.", nameof(height));
                }

                double dx = derivativeStep * cos;
                double dz = derivativeStep * sin;
                float slopeX = (float)((height(worldX + dx, worldZ + dz) - height(worldX - dx, worldZ - dz)) /
                    (2d * derivativeStep));
                dx = -derivativeStep * sin;
                dz = derivativeStep * cos;
                float slopeZ = (float)((height(worldX + dx, worldZ + dz) - height(worldX - dx, worldZ - dz)) /
                    (2d * derivativeStep));
                if (!float.IsFinite(slopeX) || !float.IsFinite(slopeZ))
                {
                    throw new ArgumentException("The height function must produce finite slopes.", nameof(height));
                }

                Vector3 normal = Vector3.Normalize(new Vector3(
                    (float)(slopeZ * sin - slopeX * cos),
                    1f,
                    (float)(-slopeX * sin - slopeZ * cos)));
                Vector3 tangent = Vector3.Normalize(new Vector3((float)cos, slopeX, (float)sin));

                var vertex = new AibouVertex
                {
                    Position = new Vector3((float)(localX * cos - localZ * sin), groundY + bias,
                        (float)(localX * sin + localZ * cos)),
                    Normal = normal,
                    TexCoord = new Vector2((float)((double)ix / segments), (float)v),
                    Tangent = new Vector4(tangent, -1f),
                    Color = Vector4.One
                };
                int vertexIndex = iz * side + ix;
                vertices[vertexIndex] = vertex;
                bounds.Encapsulate(vertex.Position);
            }
        }

        int index = 0;
        for (int iz = 0; iz < segments; iz++)
        {
            for (int ix = 0; ix < segments; ix++)
            {
                uint topLeft = (uint)(iz * side + ix);
                uint bottomLeft = topLeft + (uint)side;
                uint topRight = topLeft + 1;
                uint bottomRight = bottomLeft + 1;

                indices[index++] = topLeft;
                indices[index++] = bottomLeft;
                indices[index++] = topRight;
                indices[index++] = topRight;
                indices[index++] = bottomLeft;
                indices[index++] = bottomRight;
            }
        }

        return new AibouMesh
        {
            Name = "OutdoorDecal",
            Vertices = vertices,
            Indices = indices,
            Lods =
            [
                new MeshLod
                {
                    IndexCount = (uint)indices.Length
                }
            ],
            Bounds = bounds
        };
    }
}
