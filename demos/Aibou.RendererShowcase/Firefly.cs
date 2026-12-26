using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Core.Deformation;
using Aibou.Core.Math;
using static System.MathF;

namespace RendererShowcase;

internal sealed class Firefly : IDeformationProvider
{
    public static readonly DeformationHandle Handle = new(1);
    private readonly Matrix4x4[] _bones = [Matrix4x4.Identity, Matrix4x4.Identity, Matrix4x4.Identity];
    private readonly Matrix4x4[] _previous = [Matrix4x4.Identity, Matrix4x4.Identity, Matrix4x4.Identity];
    public ulong Version { get; private set; } = 1;

    public void Fly(float time, Vector3 position, float heading)
    {
        _bones.CopyTo(_previous, 0);
        _bones[0] = Matrix4x4.CreateFromYawPitchRoll(heading, .075f * Sin(time * 2), .055f * Sin(time * 3))
            * Matrix4x4.CreateTranslation(position);
        for (int i = 1; i <= 2; i++)
        {
            int side = i == 1 ? -1 : 1;
            Vector3 hinge = new(side * .28f, 1.22f, -.18f);
            _bones[i] = Matrix4x4.CreateRotationZ(side * (.48f + .54f * Sin(time * 12)), hinge) * _bones[0];
        }
        Version++;
    }

    public bool TryGetDeformation(DeformationHandle handle, out DeformationFrameData data)
    {
        data = new DeformationFrameData(_bones, _previous, [], [],
            new BoundingSphere(_bones[0].Translation + Vector3.UnitY * 1.2f, 1.6f), Version);
        return handle == Handle;
    }
}

internal sealed class Geometry
{
    private readonly List<AibouVertex> _vertices = [];
    private readonly List<uint> _indices = [];
    private BoundingBox _bounds = BoundingBox.Empty;

    public AibouMesh Build(string name) => new()
    {
        Name = name,
        Vertices = [.. _vertices],
        Indices = [.. _indices],
        Bounds = _bounds
    };

    private void Vertex(Vector3 p, Vector3 n, Vector3 tangent, float u, float v, uint bone)
    {
        _bounds.Encapsulate(p);
        _vertices.Add(new AibouVertex
        {
            Position = p, Normal = n, Tangent = new(tangent, 1), TexCoord = new(u, v),
            Color = Vector4.One, BoneIndex0 = bone, BoneWeights = Vector4.UnitX
        });
    }

    public void Oval(Vector3 center, Vector3 radii, uint bone = 0, int slices = 12)
    {
        int rings = slices / 2;
        for (int y = 0; y <= rings; y++)
        {
            float v = (float)y / rings;
            var (s, c) = SinCos(v * PI);
            for (int x = 0; x <= slices; x++)
            {
                float u = (float)x / slices;
                var (a, b) = SinCos(u * Tau);
                Vector3 n = new(b * s, c, a * s);
                uint k = (uint)_vertices.Count;
                Vertex(center + n * radii, Vector3.Normalize(n / radii),
                    Vector3.Normalize(new Vector3(-a, 0, b) * radii), u, v, bone);
                if (x == slices || y == rings)
                {
                    continue;
                }
                uint next = k + (uint)slices + 1;
                if (y != 0)
                {
                    _indices.AddRange([k, k + 1, next]);
                }
                if (y != rings - 1)
                {
                    _indices.AddRange([k + 1, next + 1, next]);
                }
            }
        }
    }

    public static AibouMesh Cube()
    {
        Geometry g = new();
        Vector3[] axes = [Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ];
        for (int i = 0; i < 6; i++)
        {
            Vector3 n = axes[i % 3] * (i < 3 ? 1 : -1);
            Vector3 right = axes[(i + 1) % 3];
            Vector3 up = Vector3.Cross(n, right);
            uint k = (uint)g._vertices.Count;
            g.Vertex((n - right - up) / 2, n, right, 0, 1, 0);
            g.Vertex((n + right - up) / 2, n, right, 1, 1, 0);
            g.Vertex((n + right + up) / 2, n, right, 1, 0, 0);
            g.Vertex((n - right + up) / 2, n, right, 0, 0, 0);
            g._indices.AddRange([k, k + 1, k + 2, k, k + 2, k + 3]);
        }
        return g.Build("Cut stone");
    }
}
