using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Rendering.Outdoors;
using Xunit;

namespace Aibou.UnitTests;

public sealed class OutdoorFoliageTests
{
    [Fact]
    public void CreateTile_IsDeterministicForSameTileAndSeed()
    {
        var first = OutdoorFoliage.CreateTile(128.5, -42.25, 32f, 24, 731u, (_, _) => 4.5f);
        var second = OutdoorFoliage.CreateTile(128.5, -42.25, 32f, 24, 731u, (_, _) => 4.5f);

        Assert.Equal(first.Vertices, second.Vertices);
        Assert.Equal(first.Indices, second.Indices);
        Assert.Equal(first.Bounds.Min, second.Bounds.Min);
        Assert.Equal(first.Bounds.Max, second.Bounds.Max);
    }

    [Fact]
    public void CreateTile_ChangesScatteringAcrossTiles()
    {
        var first = OutdoorFoliage.CreateTile(0d, 0d, 20f, 18, 91u, (_, _) => 0f);
        var adjacent = OutdoorFoliage.CreateTile(20d, 0d, 20f, 18, 91u, (_, _) => 0f);

        Assert.NotEqual(first.Vertices[0].Position, adjacent.Vertices[0].Position);
    }

    [Fact]
    public void CreateTile_UsesDoubleWorldCoordinatesAndKeepsGeometryTileLocal()
    {
        const double tileX = 1_000_000_000_000_000d;
        const double tileZ = -1_000_000_000_000_000d;
        const float size = 64f;
        var samples = new List<(double X, double Z)>();

        var mesh = OutdoorFoliage.CreateTile(tileX, tileZ, size, 20, 8u, (worldX, worldZ) =>
        {
            samples.Add((worldX, worldZ));
            return worldX >= tileX && worldZ >= tileZ ? 17.25f : -17.25f;
        });

        Assert.Equal(20, samples.Count);
        Assert.All(samples, sample =>
        {
            Assert.InRange(sample.X - tileX, 0d, size);
            Assert.InRange(sample.Z - tileZ, 0d, size);
        });
        Assert.Contains(samples, sample => sample.X > tileX && sample.Z > tileZ);
        Assert.All(mesh.Vertices, vertex =>
        {
            Assert.InRange(vertex.Position.X, 0f, size);
            Assert.InRange(vertex.Position.Z, 0f, size);
            Assert.True(vertex.Position.Y >= 17.25f);
        });
        Assert.Equal(17.25f, mesh.Bounds.Min.Y);
    }

    [Fact]
    public void CreateTile_PlacesRootsOnGroundAndProducesValidIndexedSurface()
    {
        const float ground = -6.75f;
        const float size = 12f;
        var mesh = OutdoorFoliage.CreateTile(300d, 700d, size, 28, 991u, (_, _) => ground);

        Assert.NotEmpty(mesh.Vertices);
        Assert.Equal(mesh.Vertices.Length, mesh.Indices.Length);
        Assert.Equal((uint)mesh.Indices.Length, mesh.Lods[0].IndexCount);
        Assert.Equal(ground, mesh.Bounds.Min.Y);
        Assert.All(mesh.Vertices, vertex =>
        {
            Assert.InRange(vertex.Position.X, 0f, size);
            Assert.InRange(vertex.Position.Z, 0f, size);
            Assert.True(float.IsFinite(vertex.Position.Y));
            Assert.InRange(vertex.Normal.Length(), 0.999f, 1.001f);
            Assert.InRange(vertex.TexCoord.X, 0f, 1f);
            Assert.InRange(vertex.TexCoord.Y, 0f, 1f);
            Assert.True(Vector3.Distance(vertex.Position, Vector3.Clamp(vertex.Position, mesh.Bounds.Min, mesh.Bounds.Max)) < 1e-5f);
        });

        for (int i = 0; i < mesh.Indices.Length; i += 3)
        {
            AibouVertex a = mesh.Vertices[(int)mesh.Indices[i]];
            AibouVertex b = mesh.Vertices[(int)mesh.Indices[i + 1]];
            AibouVertex c = mesh.Vertices[(int)mesh.Indices[i + 2]];
            Vector3 face = Vector3.Cross(b.Position - a.Position, c.Position - a.Position);
            Assert.True(face.LengthSquared() > 1e-16f);
            Assert.True(Vector3.Dot(Vector3.Normalize(face), a.Normal) > 0.999f);
        }
    }
}
