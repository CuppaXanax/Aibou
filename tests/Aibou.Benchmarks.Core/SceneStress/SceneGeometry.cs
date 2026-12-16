using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.Benchmarks.Core;

// Offline construction only. No generated LODs: the main and shadow passes use the same indices.
internal sealed class SceneGeometry
{
    private readonly List<AibouVertex> _vertices = [];
    private readonly List<uint> _indices = [];
    private BoundingBox _bounds = BoundingBox.Empty;
    internal uint Joint { get; set; }
    internal Vector2? PaletteUv { get; set; }

    private void Vertex(Vector3 p, Vector3 normal, Vector2 uv)
    {
        _bounds.Encapsulate(p);
        _vertices.Add(new AibouVertex
        {
            Position = p,
            Normal = normal,
            TexCoord = PaletteUv ?? uv,
            Tangent = new(Vector3.Normalize(Vector3.Cross(MathF.Abs(normal.Y) > .99f ? Vector3.UnitZ : Vector3.UnitY, normal)), 1),
            BoneIndex0 = Joint,
            BoneWeights = Vector4.UnitX,
            Color = Vector4.One
        });
    }

    private void QuadIndices(uint a, uint b, uint c, uint d)
    {
        _indices.Add(a);
        _indices.Add(b);
        _indices.Add(c);
        _indices.Add(a);
        _indices.Add(c);
        _indices.Add(d);
    }

    internal void Quad(Vector3 center, Vector3 u, Vector3 v, Vector2? repeats = null)
    {
        var n = Vector3.Normalize(Vector3.Cross(u, v));
        uint a = (uint)_vertices.Count;
        Vector2 uv = repeats ?? Vector2.One;
        Vertex(center - u - v, n, new(0, uv.Y));
        Vertex(center + u - v, n, uv);
        Vertex(center + u + v, n, new(uv.X, 0));
        Vertex(center - u + v, n, new(0, 0));
        QuadIndices(a, a + 1, a + 2, a + 3);
    }

    internal void Box(Vector3 center, Vector3 size, float yaw = 0)
    {
        var (sin, cos) = MathF.SinCos(yaw);
        var x = new Vector3(cos, 0, -sin) * (.5f * size.X);
        var y = Vector3.UnitY * (.5f * size.Y);
        var z = new Vector3(sin, 0, cos) * (.5f * size.Z);
        Quad(center + z, x, y);
        Quad(center - z, -x, y);
        Quad(center + x, -z, y);
        Quad(center - x, z, y);
        Quad(center + y, x, -z);
        Quad(center - y, x, z);
    }

    internal void Beam(Vector3 start, Vector3 end, float width, float depth)
    {
        var center = (start + end) * .5f;
        var y = (end - start) * .5f;
        var axis = MathF.Abs(Vector3.Normalize(y).Z) < .99f ? Vector3.UnitZ : Vector3.UnitX;
        var x = Vector3.Normalize(Vector3.Cross(y, axis)) * (width * .5f);
        var z = Vector3.Normalize(Vector3.Cross(x, y)) * (depth * .5f);
        Quad(center + z, x, y);
        Quad(center - z, -x, y);
        Quad(center + x, -z, y);
        Quad(center - x, z, y);
        Quad(center + y, x, -z);
        Quad(center - y, x, z);
    }

    internal void BeveledBox(Vector3 center, Vector3 size, float bevel, Vector2? tileSize = null)
    {
        Vector3 r = size * .5f;
        Span<Vector3> rim =
        [
            new(-r.X + bevel, 0, r.Z), new(r.X - bevel, 0, r.Z),
            new(r.X, 0, r.Z - bevel), new(r.X, 0, bevel - r.Z),
            new(r.X - bevel, 0, -r.Z), new(bevel - r.X, 0, -r.Z),
            new(-r.X, 0, bevel - r.Z), new(-r.X, 0, r.Z - bevel)
        ];
        var y = Vector3.UnitY * r.Y;
        for (int i = 0; i < rim.Length; i++)
        {
            var a = rim[i];
            var b = rim[(i + 1) % rim.Length];
            Vector2 repeats = tileSize is Vector2 tile ? new Vector2((b - a).Length(), size.Y) / tile : Vector2.One;
            Quad(center + (a + b) * .5f, (b - a) * .5f, y, repeats);
            uint first = (uint)_vertices.Count;
            Vertex(center + y, Vector3.UnitY, new(.5f));
            Vertex(center + y + a, Vector3.UnitY, new(0, 0));
            Vertex(center + y + b, Vector3.UnitY, new(1, 0));
            Vertex(center - y, -Vector3.UnitY, new(.5f));
            Vertex(center - y + b, -Vector3.UnitY, new(1, 0));
            Vertex(center - y + a, -Vector3.UnitY, new(0, 0));
            for (uint j = 0; j < 6; j++)
            {
                _indices.Add(first + j);
            }
        }
    }

    internal void Oval(Vector3 center, Vector3 radius, int sides = 10, int rings = 6)
    {
        uint start = (uint)_vertices.Count;
        for (int j = 0; j <= rings; j++)
        {
            float v = (float)j / rings;
            var (y, r) = MathF.SinCos(MathF.PI * (v - .5f));
            for (int i = 0; i <= sides; i++)
            {
                float u = (float)i / sides;
                var (s, c) = MathF.SinCos(MathF.Tau * u);
                var p = new Vector3(c * r, y, s * r);
                Vertex(center + radius * p, Vector3.Normalize(p / radius), new(u, v));
                if (j == 0 || i == 0)
                {
                    continue;
                }

                uint d = start + (uint)(j * (sides + 1) + i), b = d - (uint)sides - 1;
                if (j < rings)
                {
                    _indices.Add(b - 1);
                    _indices.Add(d - 1);
                    _indices.Add(d);
                }
                if (j > 1)
                {
                    _indices.Add(b - 1);
                    _indices.Add(d);
                    _indices.Add(b);
                }
            }
        }
    }

    internal void Column(Vector3 bottom, float height, float radius, float topRadius, int sides = 12)
    {
        Vector3 top = bottom + height * Vector3.UnitY;
        uint start = (uint)_vertices.Count;
        Vertex(bottom, -Vector3.UnitY, new(.5f));
        Vertex(top, Vector3.UnitY, new(.5f));
        for (int i = 0; i <= sides; i++)
        {
            float u = (float)i / sides;
            var (s, c) = MathF.SinCos(MathF.Tau * u);
            var radial = new Vector3(c, 0, s);
            var n = Vector3.Normalize(radial * height + Vector3.UnitY * (radius - topRadius));
            Vertex(bottom + radius * radial, n, new(u, 1));
            Vertex(top + topRadius * radial, n, new(u, 0));
            Vertex(bottom + radius * radial, -Vector3.UnitY, new(c, s));
            Vertex(top + topRadius * radial, Vector3.UnitY, new(c, s));
            if (i == 0)
            {
                continue;
            }

            uint a = start + 2 + (uint)(i - 1) * 4;
            QuadIndices(a, a + 1, a + 5, a + 4);
            _indices.Add(start);
            _indices.Add(a + 2);
            _indices.Add(a + 6);
            _indices.Add(start + 1);
            _indices.Add(a + 7);
            _indices.Add(a + 3);
        }
    }

    internal void Knot()
    {
        static Vector3 Path(float a) => .19f * new Vector3(MathF.Sin(a) + 2 * MathF.Sin(2 * a),
            MathF.Cos(a) - 2 * MathF.Cos(2 * a), -MathF.Sin(3 * a));
        for (int i = 0; i <= 256; i++)
        {
            float t = i * MathF.Tau / 256;
            var tangent = Vector3.Normalize(Path(t + .001f) - Path(t - .001f));
            var u = Vector3.Normalize(Vector3.Cross(tangent, Vector3.UnitZ));
            var v = Vector3.Cross(tangent, u);
            for (int j = 0; j <= 24; j++)
            {
                var (s, c) = MathF.SinCos(j * MathF.Tau / 24);
                var n = c * u + s * v;
                Vertex(Path(t) + .125f * n, n, new(i / 256f, j / 24f));
                if (i == 0 || j == 0)
                {
                    continue;
                }

                uint d = (uint)_vertices.Count - 1;
                QuadIndices(d - 26, d - 25, d, d - 1);
            }
        }
    }

    internal AibouMesh Build(string name) => new()
    {
        Name = name,
        Bounds = _bounds,
        Vertices = [.. _vertices],
        Indices = [.. _indices]
    };
}
