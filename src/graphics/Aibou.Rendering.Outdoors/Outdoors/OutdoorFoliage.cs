using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.Rendering.Outdoors;

/// <summary>Creates deterministic, low-poly foliage meshes for outdoor terrain tiles.</summary>
public static class OutdoorFoliage
{
    /// <summary>Builds a single reusable, root-centered plant for procedural scattering.</summary>
    public static AibouMesh CreatePlant(uint seed)
    {
        var random = new RandomStream(seed);
        var builder = new MeshBuilder();
        AddPlant(builder, ref random, 0, 0, 0, 16);
        return builder.ToMesh();
    }

    /// <summary>Creates a batched foliage mesh whose horizontal coordinates are local to the tile.</summary>
    public static AibouMesh CreateTile(
        double x,
        double z,
        float size,
        int count,
        uint seed,
        Func<double, double, float> height)
    {
        ArgumentNullException.ThrowIfNull(height);
        if (!double.IsFinite(x))
        {
            throw new ArgumentOutOfRangeException(nameof(x), "Tile coordinates must be finite.");
        }
        if (!double.IsFinite(z))
        {
            throw new ArgumentOutOfRangeException(nameof(z), "Tile coordinates must be finite.");
        }
        if (!float.IsFinite(size) || size <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(size), "Tile size must be finite and positive.");
        }
        if (count < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(count), "Plant count cannot be negative.");
        }
        if (count > int.MaxValue / 216)
        {
            throw new ArgumentOutOfRangeException(nameof(count), "The requested foliage tile is too large.");
        }

        var meshBuilder = new MeshBuilder();
        if (count == 0)
        {
            return meshBuilder.ToMesh();
        }

        var random = new RandomStream(SeedFor(x, z, seed));
        float edgeMargin = size * 0.085f;
        for (int i = 0; i < count; i++)
        {
            float rootX = edgeMargin + random.NextFloat() * (size - 2f * edgeMargin);
            float rootZ = edgeMargin + random.NextFloat() * (size - 2f * edgeMargin);
            double worldX = x + rootX;
            double worldZ = z + rootZ;
            if (!double.IsFinite(worldX))
            {
                throw new ArgumentOutOfRangeException(nameof(x), "Tile coordinates and size exceed the supported range.");
            }
            if (!double.IsFinite(worldZ))
            {
                throw new ArgumentOutOfRangeException(nameof(z), "Tile coordinates and size exceed the supported range.");
            }

            float groundY = height(worldX, worldZ);
            if (!float.IsFinite(groundY))
            {
                throw new InvalidOperationException("The ground height function returned a non-finite value.");
            }

            AddPlant(meshBuilder, ref random, rootX, groundY, rootZ, size);
        }

        return meshBuilder.ToMesh();
    }

    private static void AddPlant(MeshBuilder mesh, ref RandomStream random, float x, float y, float z, float tileSize)
    {
        float plantHeight = tileSize * (0.035f + random.NextFloat() * 0.055f);
        float rotation = random.NextFloat() * (MathF.PI * 2f);
        int bladeCount = 3 + random.NextInt(4);
        Vector3 root = new(x, y, z);
        Vector4 baseGreen = random.NextInt(5) switch
        {
            0 => new Vector4(0.20f, 0.40f, 0.13f, 1f),
            1 => new Vector4(0.27f, 0.48f, 0.16f, 1f),
            2 => new Vector4(0.32f, 0.52f, 0.18f, 1f),
            3 => new Vector4(0.23f, 0.45f, 0.21f, 1f),
            _ => new Vector4(0.37f, 0.53f, 0.20f, 1f)
        };

        for (int blade = 0; blade < bladeCount; blade++)
        {
            float angle = rotation + blade * (MathF.Tau / bladeCount) + (random.NextFloat() - 0.5f) * 0.42f;
            float height = plantHeight * (0.62f + random.NextFloat() * 0.38f);
            float lean = height * (0.20f + random.NextFloat() * 0.42f);
            float halfWidth = height * (0.075f + random.NextFloat() * 0.055f);
            Vector3 outward = new(MathF.Cos(angle), 0f, MathF.Sin(angle));
            Vector3 side = new(-outward.Z, 0f, outward.X);
            Vector3 mid = root + outward * (lean * 0.48f) + Vector3.UnitY * (height * 0.46f);
            Vector3 tip = root + outward * lean + Vector3.UnitY * height;
            Vector3 left = mid - side * halfWidth;
            Vector3 right = mid + side * halfWidth;
            Vector4 leafColor = Shade(baseGreen, 0.88f + random.NextFloat() * 0.22f);

            mesh.AddDoubleSidedTriangle(root, left, tip, leafColor);
            mesh.AddDoubleSidedTriangle(root, tip, right, Shade(leafColor, 0.92f));
        }

        int plantKind = random.NextInt(5);
        if (plantKind == 0)
        {
            AddFlower(mesh, root, plantHeight, rotation, baseGreen, ref random);
        }
        else if (plantKind == 1)
        {
            AddBroadLeaves(mesh, root, plantHeight, rotation, baseGreen);
        }
    }

    private static void AddFlower(
        MeshBuilder mesh,
        Vector3 root,
        float height,
        float rotation,
        Vector4 green,
        ref RandomStream random)
    {
        float stemHeight = height * 0.72f;
        float stemWidth = height * 0.025f;
        Vector3 top = root + Vector3.UnitY * stemHeight;
        Vector4 stemColor = Shade(green, 0.78f);
        for (int side = 0; side < 4; side++)
        {
            float angle = rotation + side * (MathF.PI * 0.5f);
            Vector3 offset = new(MathF.Cos(angle) * stemWidth, 0f, MathF.Sin(angle) * stemWidth);
            Vector3 nextOffset = new(MathF.Cos(angle + MathF.PI * 0.5f) * stemWidth, 0f, MathF.Sin(angle + MathF.PI * 0.5f) * stemWidth);
            mesh.AddDoubleSidedTriangle(root + offset, root + nextOffset, top + nextOffset, stemColor);
            mesh.AddDoubleSidedTriangle(root + offset, top + nextOffset, top + offset, stemColor);
        }

        Vector4 petalColor = random.NextInt(3) switch
        {
            0 => new Vector4(0.94f, 0.36f, 0.28f, 1f),
            1 => new Vector4(0.93f, 0.76f, 0.30f, 1f),
            _ => new Vector4(0.78f, 0.43f, 0.77f, 1f)
        };
        float petalRadius = height * 0.17f;
        Vector3 flowerCenter = top + Vector3.UnitY * (height * 0.045f);
        for (int petal = 0; petal < 5; petal++)
        {
            float angle = rotation + petal * (MathF.Tau / 5f);
            Vector3 direction = new(MathF.Cos(angle), 0f, MathF.Sin(angle));
            Vector3 side = new(-direction.Z, 0f, direction.X);
            Vector3 outer = flowerCenter + direction * petalRadius;
            Vector3 upper = flowerCenter + direction * (petalRadius * 0.58f) + Vector3.UnitY * (petalRadius * 0.45f);
            Vector3 lateral = flowerCenter + side * (petalRadius * 0.46f);
            mesh.AddDoubleSidedTriangle(flowerCenter, upper, outer, petalColor);
            mesh.AddDoubleSidedTriangle(flowerCenter, outer, lateral, Shade(petalColor, 0.88f));
        }

        float centerRadius = height * 0.045f;
        Vector3 centerTop = flowerCenter + Vector3.UnitY * centerRadius;
        Vector4 centerColor = new(0.98f, 0.82f, 0.30f, 1f);
        mesh.AddDoubleSidedTriangle(
            flowerCenter + new Vector3(-centerRadius, 0f, 0f),
            flowerCenter + new Vector3(0f, 0f, -centerRadius),
            centerTop,
            centerColor);
        mesh.AddDoubleSidedTriangle(
            flowerCenter + new Vector3(0f, 0f, -centerRadius),
            flowerCenter + new Vector3(centerRadius, 0f, 0f),
            centerTop,
            centerColor);
        mesh.AddDoubleSidedTriangle(
            flowerCenter + new Vector3(centerRadius, 0f, 0f),
            flowerCenter + new Vector3(0f, 0f, centerRadius),
            centerTop,
            centerColor);
        mesh.AddDoubleSidedTriangle(
            flowerCenter + new Vector3(0f, 0f, centerRadius),
            flowerCenter + new Vector3(-centerRadius, 0f, 0f),
            centerTop,
            centerColor);
    }

    private static void AddBroadLeaves(MeshBuilder mesh, Vector3 root, float height, float rotation, Vector4 green)
    {
        for (int leaf = 0; leaf < 3; leaf++)
        {
            float angle = rotation + leaf * (MathF.Tau / 3f);
            Vector3 outward = new(MathF.Cos(angle), 0f, MathF.Sin(angle));
            Vector3 side = new(-outward.Z, 0f, outward.X);
            Vector3 basePoint = root + Vector3.UnitY * (height * 0.16f);
            Vector3 tip = root + outward * (height * 0.28f) + Vector3.UnitY * (height * (0.44f + leaf * 0.04f));
            Vector3 ridge = Vector3.Lerp(basePoint, tip, 0.52f) + Vector3.UnitY * (height * 0.055f);
            float width = height * 0.11f;
            Vector3 left = ridge - side * width;
            Vector3 right = ridge + side * width;
            mesh.AddDoubleSidedTriangle(basePoint, left, tip, Shade(green, 1.08f));
            mesh.AddDoubleSidedTriangle(basePoint, tip, right, Shade(green, 0.94f));
        }
    }

    private static Vector4 Shade(Vector4 color, float factor) =>
        new(MathF.Min(color.X * factor, 1f), MathF.Min(color.Y * factor, 1f), MathF.Min(color.Z * factor, 1f), color.W);

    internal static ulong SeedFor(double x, double z, uint seed)
    {
        ulong state = seed;
        state = Mix(state ^ unchecked((ulong)BitConverter.DoubleToInt64Bits(x)));
        return Mix(state ^ unchecked((ulong)BitConverter.DoubleToInt64Bits(z)));
    }

    private static ulong Mix(ulong value)
    {
        value += 0x9E3779B97F4A7C15ul;
        value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9ul;
        value = (value ^ (value >> 27)) * 0x94D049BB133111EBul;
        return value ^ (value >> 31);
    }

    internal struct RandomStream(ulong state)
    {
        private ulong _state = state;

        public float NextFloat()
        {
            _state += 0x9E3779B97F4A7C15ul;
            ulong value = _state;
            value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9ul;
            value = (value ^ (value >> 27)) * 0x94D049BB133111EBul;
            value ^= value >> 31;
            return (value >> 40) * (1f / 16777216f);
        }

        public int NextInt(int exclusiveMax) => (int)(NextFloat() * exclusiveMax);
    }

    private sealed class MeshBuilder
    {
        private readonly List<AibouVertex> _vertices = [];
        private readonly List<uint> _indices = [];
        private Vector3 _minimum = new(float.MaxValue);
        private Vector3 _maximum = new(float.MinValue);

        public void AddDoubleSidedTriangle(Vector3 a, Vector3 b, Vector3 c, Vector4 color)
        {
            AddTriangle(a, b, c, color);
            AddTriangle(c, b, a, color);
        }

        private void AddTriangle(Vector3 a, Vector3 b, Vector3 c, Vector4 color)
        {
            Vector3 cross = Vector3.Cross(b - a, c - a);
            float lengthSquared = cross.LengthSquared();
            if (!float.IsFinite(lengthSquared) || lengthSquared <= 1e-16f)
            {
                return;
            }

            Vector3 normal = cross / MathF.Sqrt(lengthSquared);
            Vector3 tangent = Vector3.Normalize(c - a);
            uint start = (uint)_vertices.Count;
            AddVertex(a, normal, tangent, new Vector2(0f, 0f), color);
            AddVertex(b, normal, tangent, new Vector2(0.5f, 1f), color);
            AddVertex(c, normal, tangent, new Vector2(1f, 0f), color);
            _indices.Add(start);
            _indices.Add(start + 1);
            _indices.Add(start + 2);
        }

        private void AddVertex(Vector3 position, Vector3 normal, Vector3 tangent, Vector2 uv, Vector4 color)
        {
            var vertex = new AibouVertex
            {
                Position = position,
                Normal = normal,
                TexCoord = uv,
                Tangent = new Vector4(tangent, -1f),
                Color = color
            };
            _vertices.Add(vertex);
            _minimum = Vector3.Min(_minimum, position);
            _maximum = Vector3.Max(_maximum, position);
        }

        public AibouMesh ToMesh() => new()
        {
            Name = "Outdoor foliage",
            Vertices = _vertices.ToArray(),
            Indices = _indices.ToArray(),
            Lods = [new MeshLod { IndexCount = (uint)_indices.Count }],
            Bounds = _vertices.Count == 0 ? new BoundingBox(Vector3.Zero, Vector3.Zero) : new BoundingBox(_minimum, _maximum)
        };
    }
}
