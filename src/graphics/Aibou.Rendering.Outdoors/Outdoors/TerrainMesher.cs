using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.Rendering.Outdoors;

internal sealed class TerrainMesher(TerrainRecipe recipe, long tileX, long tileZ, int size, int segments, int lod)
{
    private readonly double _x = tileX * (double)size;
    private readonly double _z = tileZ * (double)size;
    private readonly double _step = (double)size / segments;
    private readonly int _stride = 1 << lod;
    private readonly int _cells = segments >> lod;
    private readonly Dictionary<(int X, int Z), int> _lookup = [];
    private readonly List<AibouVertex> _vertices = [];
    private readonly List<int> _indices = [];
    private readonly int[] _starts = new int[(segments >> lod) * (segments >> lod) + 1];

    public List<TerrainBatch> Build(AssetHandle<AibouMaterial> ground,
        Func<TerrainSample, AssetHandle<AibouMaterial>>? surface, TerrainRecipe.Species[] plants)
    {
        for (int z = 0; z < _cells; z++)
        {
            for (int x = 0; x < _cells; x++)
            {
                _starts[z * _cells + x] = _indices.Count;
                Cell(x * _stride, z * _stride);
            }
        }
        _starts[^1] = _indices.Count;
        Dictionary<AssetHandle<AibouMaterial>, BatchBuilder> groups = [];
        for (int i = 0; i < _indices.Count; i += 3)
        {
            var material = ground;
            if (surface is not null)
            {
                Vector3 p = (_vertices[_indices[i]].Position + _vertices[_indices[i + 1]].Position +
                    _vertices[_indices[i + 2]].Position) / 3;
                material = surface(Sample(p.X, p.Z));
            }
            if (!groups.TryGetValue(material, out var batch))
            {
                batch = new BatchBuilder();
                groups.Add(material, batch);
            }
            for (int j = i; j < i + 3; j++)
            {
                batch.AddIndex(_indices[j], _vertices[_indices[j]]);
            }
        }
        List<TerrainBatch> result = [];
        foreach (var (material, batch) in groups)
        {
            result.Add(batch.Finish(material, 0));
        }
        foreach (var species in plants)
        {
            Scatter(species, result);
        }
        return result;
    }

    private TerrainSample Sample(double x, double z)
    {
        x += _x;
        z += _z;
        double dx = ((double)recipe.Height(x + _step, z) - recipe.Height(x - _step, z)) / (2 * _step);
        double dz = ((double)recipe.Height(x, z + _step) - recipe.Height(x, z - _step)) / (2 * _step);
        return new(x, z, recipe.Height(x, z), OutdoorTerrain.Normalize(-dx, 1, -dz));
    }

    private int Vertex(int x, int z)
    {
        if (_lookup.TryGetValue((x, z), out int index))
        {
            return index;
        }
        index = _vertices.Count;
        var sample = Sample(x * _step, z * _step);
        Vector3 n = sample.Normal;
        _vertices.Add(new AibouVertex
        {
            Position = new((float)(x * _step), sample.Height, (float)(z * _step)),
            Normal = n,
            Tangent = new(OutdoorTerrain.Normalize(n.Y, -n.X, 0), -1),
            TexCoord = new((float)x / segments, (float)z / segments)
        });
        _lookup.Add((x, z), index);
        return index;
    }

    private void Cell(int x, int z)
    {
        int right = x + _stride, bottom = z + _stride;
        if (_stride == 1 || (x > 0 && z > 0 && right < segments && bottom < segments))
        {
            int a = Vertex(x, z), b = Vertex(right, z), c = Vertex(x, bottom), d = Vertex(right, bottom);
            Triangle(a, c, b);
            Triangle(b, c, d);
            return;
        }

        // Only the tile perimeter keeps every fine sample. Fan each affected cell to its
        // center so even corners and arbitrary neighbor LOD differences have no T-junctions.
        int center = Vertex(x + _stride / 2, z + _stride / 2);
        int previous = Vertex(x, z);
        void Edge(int u, int v)
        {
            int next = Vertex(u, v);
            Triangle(center, previous, next);
            previous = next;
        }
        int leftStep = x == 0 ? 1 : _stride, bottomStep = bottom == segments ? 1 : _stride;
        int rightStep = right == segments ? 1 : _stride, topStep = z == 0 ? 1 : _stride;
        for (int i = leftStep; i <= _stride; i += leftStep)
        {
            Edge(x, z + i);
        }
        for (int i = bottomStep; i <= _stride; i += bottomStep)
        {
            Edge(x + i, bottom);
        }
        for (int i = rightStep; i <= _stride; i += rightStep)
        {
            Edge(right, bottom - i);
        }
        for (int i = topStep; i <= _stride; i += topStep)
        {
            Edge(right - i, z);
        }
    }

    private void Triangle(int a, int b, int c)
    {
        _indices.Add(a);
        _indices.Add(b);
        _indices.Add(c);
    }

    private float Ground(float x, float z)
    {
        int column = Math.Min((int)(x / (_step * _stride)), _cells - 1);
        int row = Math.Min((int)(z / (_step * _stride)), _cells - 1);
        int cell = row * _cells + column;
        for (int i = _starts[cell]; i < _starts[cell + 1]; i += 3)
        {
            Vector3 a = _vertices[_indices[i]].Position;
            Vector3 b = _vertices[_indices[i + 1]].Position - a;
            Vector3 c = _vertices[_indices[i + 2]].Position - a;
            double px = x - a.X, pz = z - a.Z;
            double det = (double)b.X * c.Z - (double)b.Z * c.X;
            double u = (px * c.Z - pz * c.X) / det;
            double v = (pz * b.X - px * b.Z) / det;
            if (u >= -1e-6 && v >= -1e-6 && u + v <= 1.000001)
            {
                return (float)(a.Y + u * b.Y + v * c.Y);
            }
        }
        throw new InvalidOperationException("Scatter candidate missed the terrain surface.");
    }

    private void Scatter(TerrainRecipe.Species species, List<TerrainBatch> result)
    {
        var random = new OutdoorFoliage.RandomStream(OutdoorFoliage.SeedFor(_x, _z, species.Seed));
        var batch = new BatchBuilder();
        int count = 0;
        for (int i = 0; i < (species.Candidates >> lod); i++)
        {
            float x = random.NextFloat() * size, z = random.NextFloat() * size;
            float scale = float.Lerp(species.MinScale, species.MaxScale, random.NextFloat());
            var yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, random.NextFloat() * MathF.Tau);
            float density = species.Density(Sample(x, z));
            if (!(density >= 0 && density <= 1))
            {
                throw new InvalidOperationException("Density must be in [0, 1].");
            }
            if (random.NextFloat() >= density)
            {
                continue;
            }
            Vector3 root = new(x, Ground(x, z), z);
            double phase = (_x + x) * 0.71 + (_z + z) * 0.37;
            batch.AddPlant(species, root, yaw, scale, (float)Math.Sin(phase), (float)Math.Cos(phase));
            count++;
        }
        if (count > 0)
        {
            result.Add(batch.Finish(species.Material, count));
        }
    }

    private sealed class BatchBuilder
    {
        private readonly Dictionary<int, uint> _remap = [];
        private readonly List<AibouVertex> _vertices = [];
        private readonly List<uint> _indices = [];
        private readonly List<Vector3> _sine = [];
        private readonly List<Vector3> _cosine = [];
        private BoundingBox _bounds = BoundingBox.Empty;

        public void AddIndex(int source, AibouVertex vertex)
        {
            if (!_remap.TryGetValue(source, out uint index))
            {
                index = (uint)_vertices.Count;
                _remap.Add(source, index);
                _vertices.Add(vertex);
                _bounds.Encapsulate(vertex.Position);
            }
            _indices.Add(index);
        }

        public void AddPlant(TerrainRecipe.Species species, Vector3 root, Quaternion yaw, float scale, float sin, float cos)
        {
            uint start = (uint)_vertices.Count;
            foreach (var source in species.Prototype.Vertices)
            {
                var vertex = source;
                vertex.Position = root + Vector3.Transform(source.Position * scale, yaw);
                vertex.Normal = Vector3.Transform(source.Normal, yaw);
                Vector3 tangent = new(source.Tangent.X, source.Tangent.Y, source.Tangent.Z);
                vertex.Tangent = new(Vector3.Transform(tangent, yaw), source.Tangent.W);
                _vertices.Add(vertex);
                Vector3 delta = Vector3.UnitX * (MathF.Max(0, source.Position.Y) * scale * species.Bend);
                _bounds.Encapsulate(vertex.Position - delta);
                _bounds.Encapsulate(vertex.Position + delta);
                if (species.Bend > 0)
                {
                    _sine.Add(delta * sin);
                    _cosine.Add(delta * cos);
                }
            }
            foreach (uint index in species.Prototype.Indices)
            {
                _indices.Add(start + index);
            }
        }

        public TerrainBatch Finish(AssetHandle<AibouMaterial> material, int count) => new(new AibouMesh
        {
            Name = count == 0 ? "Terrain" : "Vegetation",
            Vertices = [.. _vertices],
            Indices = [.. _indices],
            Bounds = _bounds,
            Lods = [new() { IndexCount = (uint)_indices.Count }],
            MorphTargets = _sine.Count == 0 ? [] :
            [
                new() { Name = "Wind sine", PositionDeltas = [.. _sine] },
                new() { Name = "Wind cosine", PositionDeltas = [.. _cosine] }
            ]
        }, material, count);
    }
}
