using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.IntegrationTests;

internal static class LightingTestMeshes
{
    public static AibouMesh CreatePlane(float width, float depth, bool facingDown = false, string name = "Plane")
    {
        float hx = width * 0.5f;
        float hz = depth * 0.5f;
        Vector3 n = facingDown ? -Vector3.UnitY : Vector3.UnitY;

        AibouVertex[] verts =
        [
            new() { Position = new(-hx, 0f, -hz), Normal = n, TexCoord = new(0f, 0f) },
            new() { Position = new( hx, 0f, -hz), Normal = n, TexCoord = new(1f, 0f) },
            new() { Position = new( hx, 0f,  hz), Normal = n, TexCoord = new(1f, 1f) },
            new() { Position = new(-hx, 0f,  hz), Normal = n, TexCoord = new(0f, 1f) }
        ];

        uint[] indices = facingDown
            ? [0u, 1u, 2u, 0u, 2u, 3u]
            : [0u, 2u, 1u, 0u, 3u, 2u];

        return new AibouMesh
        {
            Name = name,
            Vertices = verts,
            Indices = indices,
            Bounds = new BoundingBox(new(-hx, -0.05f, -hz), new(hx, 0.05f, hz))
        };
    }

    public static AibouMesh CreateBox(float width, float height, float depth, string name = "Box")
    {
        float hx = width * 0.5f;
        float hy = height * 0.5f;
        float hz = depth * 0.5f;

        AibouVertex[] verts =
        [
            // +Z
            new() { Position = new(-hx, -hy,  hz), Normal = Vector3.UnitZ, TexCoord = new(0f, 1f) },
            new() { Position = new( hx, -hy,  hz), Normal = Vector3.UnitZ, TexCoord = new(1f, 1f) },
            new() { Position = new( hx,  hy,  hz), Normal = Vector3.UnitZ, TexCoord = new(1f, 0f) },
            new() { Position = new(-hx,  hy,  hz), Normal = Vector3.UnitZ, TexCoord = new(0f, 0f) },
            // -Z
            new() { Position = new( hx, -hy, -hz), Normal = -Vector3.UnitZ, TexCoord = new(0f, 1f) },
            new() { Position = new(-hx, -hy, -hz), Normal = -Vector3.UnitZ, TexCoord = new(1f, 1f) },
            new() { Position = new(-hx,  hy, -hz), Normal = -Vector3.UnitZ, TexCoord = new(1f, 0f) },
            new() { Position = new( hx,  hy, -hz), Normal = -Vector3.UnitZ, TexCoord = new(0f, 0f) },
            // +X
            new() { Position = new( hx, -hy,  hz), Normal = Vector3.UnitX, TexCoord = new(0f, 1f) },
            new() { Position = new( hx, -hy, -hz), Normal = Vector3.UnitX, TexCoord = new(1f, 1f) },
            new() { Position = new( hx,  hy, -hz), Normal = Vector3.UnitX, TexCoord = new(1f, 0f) },
            new() { Position = new( hx,  hy,  hz), Normal = Vector3.UnitX, TexCoord = new(0f, 0f) },
            // -X
            new() { Position = new(-hx, -hy, -hz), Normal = -Vector3.UnitX, TexCoord = new(0f, 1f) },
            new() { Position = new(-hx, -hy,  hz), Normal = -Vector3.UnitX, TexCoord = new(1f, 1f) },
            new() { Position = new(-hx,  hy,  hz), Normal = -Vector3.UnitX, TexCoord = new(1f, 0f) },
            new() { Position = new(-hx,  hy, -hz), Normal = -Vector3.UnitX, TexCoord = new(0f, 0f) },
            // +Y
            new() { Position = new(-hx,  hy,  hz), Normal = Vector3.UnitY, TexCoord = new(0f, 1f) },
            new() { Position = new( hx,  hy,  hz), Normal = Vector3.UnitY, TexCoord = new(1f, 1f) },
            new() { Position = new( hx,  hy, -hz), Normal = Vector3.UnitY, TexCoord = new(1f, 0f) },
            new() { Position = new(-hx,  hy, -hz), Normal = Vector3.UnitY, TexCoord = new(0f, 0f) },
            // -Y
            new() { Position = new(-hx, -hy, -hz), Normal = -Vector3.UnitY, TexCoord = new(0f, 1f) },
            new() { Position = new( hx, -hy, -hz), Normal = -Vector3.UnitY, TexCoord = new(1f, 1f) },
            new() { Position = new( hx, -hy,  hz), Normal = -Vector3.UnitY, TexCoord = new(1f, 0f) },
            new() { Position = new(-hx, -hy,  hz), Normal = -Vector3.UnitY, TexCoord = new(0f, 0f) },
        ];

        uint[] indices = new uint[36];
        for (uint f = 0; f < 6; f++)
        {
            uint b = f * 4;
            uint o = f * 6;
            indices[o + 0] = b + 0;
            indices[o + 1] = b + 1;
            indices[o + 2] = b + 2;
            indices[o + 3] = b + 0;
            indices[o + 4] = b + 2;
            indices[o + 5] = b + 3;
        }

        return new AibouMesh
        {
            Name = name,
            Vertices = verts,
            Indices = indices,
            Bounds = new BoundingBox(new(-hx, -hy, -hz), new(hx, hy, hz))
        };
    }
}
