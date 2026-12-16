using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;

namespace Aibou.Samples.Shared.Showcase;

/// <summary>
/// Platform-neutral procedural mesh builders and color helpers shared by all showcase scenes.
/// </summary>
public static class ShowcaseMeshFactory
{
    public static AibouMesh CreateBoxMesh(string name, float sx, float sy, float sz)
    {
        float hx = sx * 0.5f, hy = sy * 0.5f, hz = sz * 0.5f;
        var verts = new List<AibouVertex>(24);
        var idx = new List<uint>(36);

        void Face(Vector3 n, Vector3 tangent, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            uint baseV = (uint)verts.Count;
            var t4 = new Vector4(tangent, 1f);
            verts.Add(new AibouVertex { Position = a, Normal = n, TexCoord = new(0, 0), Tangent = t4, Color = Vector4.One });
            verts.Add(new AibouVertex { Position = b, Normal = n, TexCoord = new(1, 0), Tangent = t4, Color = Vector4.One });
            verts.Add(new AibouVertex { Position = c, Normal = n, TexCoord = new(1, 1), Tangent = t4, Color = Vector4.One });
            verts.Add(new AibouVertex { Position = d, Normal = n, TexCoord = new(0, 1), Tangent = t4, Color = Vector4.One });
            idx.AddRange([baseV, baseV + 1, baseV + 2, baseV, baseV + 2, baseV + 3]);
        }

        Face(Vector3.UnitY, Vector3.UnitX, new(-hx, hy, hz), new(hx, hy, hz), new(hx, hy, -hz), new(-hx, hy, -hz));
        Face(-Vector3.UnitY, Vector3.UnitX, new(-hx, -hy, -hz), new(hx, -hy, -hz), new(hx, -hy, hz), new(-hx, -hy, hz));
        Face(Vector3.UnitZ, Vector3.UnitX, new(-hx, -hy, hz), new(hx, -hy, hz), new(hx, hy, hz), new(-hx, hy, hz));
        Face(-Vector3.UnitZ, -Vector3.UnitX, new(hx, -hy, -hz), new(-hx, -hy, -hz), new(-hx, hy, -hz), new(hx, hy, -hz));
        Face(Vector3.UnitX, -Vector3.UnitZ, new(hx, -hy, hz), new(hx, -hy, -hz), new(hx, hy, -hz), new(hx, hy, hz));
        Face(-Vector3.UnitX, Vector3.UnitZ, new(-hx, -hy, -hz), new(-hx, -hy, hz), new(-hx, hy, hz), new(-hx, hy, -hz));

        return GeometryPreprocessor.BuildLodsAndMeshlets(name, [.. verts], [.. idx]);
    }

    public static AibouMesh CreateSphereMesh(string name, float radius, int rings = 24, int slices = 32)
    {
        var verts = new List<AibouVertex>((rings + 1) * (slices + 1));
        var idx = new List<uint>(rings * slices * 6);

        for (int y = 0; y <= rings; y++)
        {
            float v = (float)y / rings;
            float phi = v * MathF.PI;
            float sinPhi = MathF.Sin(phi);
            float cosPhi = MathF.Cos(phi);

            for (int x = 0; x <= slices; x++)
            {
                float u = (float)x / slices;
                float theta = u * MathF.PI * 2f;
                float cosTheta = MathF.Cos(theta);
                float sinTheta = MathF.Sin(theta);

                var n = new Vector3(sinPhi * cosTheta, cosPhi, sinPhi * sinTheta);
                var tangent = new Vector3(-sinTheta, 0f, cosTheta);
                verts.Add(new AibouVertex
                {
                    Position = n * radius,
                    Normal = n,
                    TexCoord = new(u, v),
                    Tangent = new Vector4(tangent, 1f),
                    Color = Vector4.One
                });
            }
        }

        int stride = slices + 1;
        for (int y = 0; y < rings; y++)
        {
            for (int x = 0; x < slices; x++)
            {
                uint a = (uint)(y * stride + x);
                uint b = a + 1;
                uint c = (uint)((y + 1) * stride + x);
                uint d = c + 1;
                idx.AddRange([a, c, b, b, c, d]);
            }
        }

        return GeometryPreprocessor.BuildLodsAndMeshlets(name, [.. verts], [.. idx]);
    }

    public static AibouMesh CreateCylinderMesh(string name, float radius, float height, int slices = 24)
    {
        float halfH = height * 0.5f;
        var verts = new List<AibouVertex>(slices * 4 + 4);
        var idx = new List<uint>(slices * 12);

        for (int i = 0; i <= slices; i++)
        {
            float u = (float)i / slices;
            float theta = u * MathF.PI * 2f;
            float cx = MathF.Cos(theta);
            float cz = MathF.Sin(theta);
            var n = new Vector3(cx, 0f, cz);
            var t4 = new Vector4(-cz, 0f, cx, 1f);

            verts.Add(new AibouVertex { Position = new(cx * radius, -halfH, cz * radius), Normal = n, TexCoord = new(u, 1f), Tangent = t4, Color = Vector4.One });
            verts.Add(new AibouVertex { Position = new(cx * radius, halfH, cz * radius), Normal = n, TexCoord = new(u, 0f), Tangent = t4, Color = Vector4.One });
        }

        for (int i = 0; i < slices; i++)
        {
            uint b0 = (uint)(i * 2);
            uint t0 = b0 + 1;
            uint b1 = b0 + 2;
            uint t1 = b0 + 3;
            idx.AddRange([b0, b1, t0, t0, b1, t1]);
        }

        uint topCenter = (uint)verts.Count;
        verts.Add(new AibouVertex { Position = new(0f, halfH, 0f), Normal = Vector3.UnitY, TexCoord = new(0.5f, 0.5f), Tangent = new(1, 0, 0, 1), Color = Vector4.One });
        uint topStart = (uint)verts.Count;
        for (int i = 0; i <= slices; i++)
        {
            float theta = (float)i / slices * MathF.PI * 2f;
            float cx = MathF.Cos(theta);
            float cz = MathF.Sin(theta);
            verts.Add(new AibouVertex { Position = new(cx * radius, halfH, cz * radius), Normal = Vector3.UnitY, TexCoord = new(0.5f + cx * 0.5f, 0.5f + cz * 0.5f), Tangent = new(1, 0, 0, 1), Color = Vector4.One });
        }
        for (int i = 0; i < slices; i++)
        {
            idx.AddRange([topCenter, topStart + (uint)i + 1, topStart + (uint)i]);
        }

        uint botCenter = (uint)verts.Count;
        verts.Add(new AibouVertex { Position = new(0f, -halfH, 0f), Normal = -Vector3.UnitY, TexCoord = new(0.5f, 0.5f), Tangent = new(1, 0, 0, 1), Color = Vector4.One });
        uint botStart = (uint)verts.Count;
        for (int i = 0; i <= slices; i++)
        {
            float theta = (float)i / slices * MathF.PI * 2f;
            float cx = MathF.Cos(theta);
            float cz = MathF.Sin(theta);
            verts.Add(new AibouVertex { Position = new(cx * radius, -halfH, cz * radius), Normal = -Vector3.UnitY, TexCoord = new(0.5f + cx * 0.5f, 0.5f + cz * 0.5f), Tangent = new(1, 0, 0, 1), Color = Vector4.One });
        }
        for (int i = 0; i < slices; i++)
        {
            idx.AddRange([botCenter, botStart + (uint)i, botStart + (uint)i + 1]);
        }

        return GeometryPreprocessor.BuildLodsAndMeshlets(name, [.. verts], [.. idx]);
    }

    public static AibouMesh CreateFloorQuad(string name, float halfSize)
    {
        AibouVertex[] verts =
        [
            new() { Position = new(-halfSize, 0f, -halfSize), Normal = Vector3.UnitY, TexCoord = new(0, 0), Tangent = new(1, 0, 0, 1), Color = Vector4.One },
            new() { Position = new(halfSize, 0f, -halfSize), Normal = Vector3.UnitY, TexCoord = new(1, 0), Tangent = new(1, 0, 0, 1), Color = Vector4.One },
            new() { Position = new(halfSize, 0f, halfSize), Normal = Vector3.UnitY, TexCoord = new(1, 1), Tangent = new(1, 0, 0, 1), Color = Vector4.One },
            new() { Position = new(-halfSize, 0f, halfSize), Normal = Vector3.UnitY, TexCoord = new(0, 1), Tangent = new(1, 0, 0, 1), Color = Vector4.One },
        ];
        uint[] idx = [0, 2, 1, 0, 3, 2];
        return GeometryPreprocessor.BuildLodsAndMeshlets(name, verts, idx);
    }

    public static Vector3 HsvToRgb(float h, float s, float v)
    {
        h = ((h % 1f) + 1f) % 1f;
        float c = v * s;
        float x = c * (1f - MathF.Abs((h * 6f) % 2f - 1f));
        float m = v - c;
        Vector3 rgb = (h * 6f) switch
        {
            < 1f => new(c, x, 0f),
            < 2f => new(x, c, 0f),
            < 3f => new(0f, c, x),
            < 4f => new(0f, x, c),
            < 5f => new(x, 0f, c),
            _ => new(c, 0f, x)
        };
        return rgb + new Vector3(m);
    }
}
