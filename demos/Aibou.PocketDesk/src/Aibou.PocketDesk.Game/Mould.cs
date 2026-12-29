using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using static System.MathF;

namespace PocketDesk;

// X across the face, +Z towards the headphone jack, +Y out of the glass.
internal readonly record struct Mould(float Width, float Height, float Depth, float Radius, float Bevel, float Chin, bool CurvedBase)
{
    public AibouMesh Bake(string name)
    {
        List<AibouVertex> vertices = [];
        List<uint> indices = [];
        float w = Width / 2, h = Height / 2, d = Depth / 2;
        int Vertex(Vector3 point, Vector3 normal)
        {
            var tangent = Vector3.Cross(normal, Vector3.UnitZ);
            vertices.Add(new()
            {
                Position = point,
                Normal = normal,
                Color = Vector4.One,
                Tangent = new(tangent.LengthSquared() < .00001f ? Vector3.UnitX : Vector3.Normalize(tangent), 1),
                TexCoord = new(.5f + point.X / (2 * w), .5f + point.Z / (2 * d))
            });
            return vertices.Count - 1;
        }
        void Face(int a, int b, int c)
        {
            var p = vertices[a];
            var q = vertices[b];
            var r = vertices[c];
            var cross = Vector3.Cross(q.Position - p.Position, r.Position - p.Position);
            if (cross.LengthSquared() < 1e-16f)
            {
                return;
            }

            if (Vector3.Dot(cross, p.Normal + q.Normal + r.Normal) <= 0)
            {
                throw new InvalidOperationException($"Inward face: {name}");
            }

            indices.Add((uint)a);
            indices.Add((uint)b);
            indices.Add((uint)c);
        }

        int bottom = Vertex(new(0, -h, 0), -Vector3.UnitY);
        int top = Vertex(new(0, h, 0), Vector3.UnitY);
        int steps = Radius > .25f ? 12 : 5;
        int count = 4 * (steps + 1);
        int previous = -1;
        for (int row = 0; row < 8; row++)
        {
            float angle = (row < 4 ? row - 3 : row - 4) * PI / 6;
            float y = (row < 4 ? -1 : 1) * (h - Bevel) + Bevel * Sin(angle);
            int start = vertices.Count;
            for (int corner = 0; corner < 4; corner++)
            {
                bool curved = CurvedBase && corner < 2;
                float rz = curved ? 1.08f : corner == 0 && Chin > 0 ? Chin : Radius;
                float rx = curved ? w - .01f : rz;
                float x = (corner is 0 or 3 ? 1 : -1) * (w - rx);
                float z = (corner < 2 ? 1 : -1) * (d - rz);
                for (int j = 0; j <= steps; j++)
                {
                    var (s, c) = SinCos((corner + j / (float)steps) * PI / 2);
                    float inset = Bevel * (1 - Cos(angle));
                    var normal = Vector2.Normalize(new(c * rz, s * rx));
                    Vertex(new(x + c * (rx - inset), y, z + s * (rz - inset)),
                        new(normal.X * Cos(angle), Sin(angle), normal.Y * Cos(angle)));
                }
            }
            for (int i = 0; i < count; i++)
            {
                int j = (i + 1) % count;
                if (row == 0)
                {
                    Face(bottom, start + i, start + j);
                }

                if (row == 7)
                {
                    Face(top, start + j, start + i);
                }

                if (previous < 0)
                {
                    continue;
                }

                Face(previous + i, start + i, start + j);
                Face(previous + i, start + j, previous + j);
            }
            previous = start;
        }
        return new()
        {
            Name = name,
            Vertices = [.. vertices],
            Indices = [.. indices],
            Bounds = new BoundingBox(new(-w, -h, -d), new(w, h, d)),
            Lods = [new() { IndexCount = (uint)indices.Count }]
        };
    }
}
