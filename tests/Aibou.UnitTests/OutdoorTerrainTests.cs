using System.Numerics;
using Aibou.Rendering.Outdoors;
using Xunit;

namespace Aibou.UnitTests;

public sealed class OutdoorTerrainTests
{
    [Fact]
    public void CreateTile_UsesGlobalDoubleSamplesAndLocalCoordinatesAtLargeNegativeOrigins()
    {
        const double x = -1_000_000_000_000d;
        const double z = 1_000_000_000_000d;
        List<(double X, double Z)> samples = [];

        var mesh = OutdoorTerrain.CreateTile(x, z, 4f, 2, (sampleX, sampleZ) =>
        {
            samples.Add((sampleX, sampleZ));
            return (float)((sampleX - x) + (sampleZ - z));
        });

        Assert.Contains(samples, sample => sample.X == x + 2d && sample.Z == z + 2d);
        Assert.Equal(new Vector3(0f, 0f, 0f), mesh.Vertices[0].Position);
        Assert.Equal(new Vector3(4f, 8f, 4f), mesh.Vertices[^1].Position);
        Assert.Equal(new Vector3(0f, 0f, 0f), mesh.Bounds.Min);
        Assert.Equal(new Vector3(4f, 8f, 4f), mesh.Bounds.Max);
    }

    [Fact]
    public void CreateTile_ProducesMatchingNormalsAndAttributesAcrossSharedBorders()
    {
        const double x = -13.25d;
        const double z = 7.5d;
        const float size = 4f;
        const int segments = 4;
        static float Height(double sampleX, double sampleZ) =>
            (float)(0.2d * sampleX + 0.35d * sampleZ + 0.01d * sampleX * sampleZ);

        var left = OutdoorTerrain.CreateTile(x, z, size, segments, Height);
        var right = OutdoorTerrain.CreateTile(x + size, z, size, segments, Height);

        for (int row = 0; row <= segments; row++)
        {
            var leftVertex = left.Vertices[row * (segments + 1) + segments];
            var rightVertex = right.Vertices[row * (segments + 1)];
            Assert.Equal(leftVertex.Position.Y, rightVertex.Position.Y);
            Assert.InRange(Vector3.Distance(leftVertex.Normal, rightVertex.Normal), 0f, 1e-6f);
            Vector3 leftTangent = new(leftVertex.Tangent.X, leftVertex.Tangent.Y, leftVertex.Tangent.Z);
            Vector3 rightTangent = new(rightVertex.Tangent.X, rightVertex.Tangent.Y, rightVertex.Tangent.Z);
            Assert.InRange(Vector3.Distance(leftTangent, rightTangent), 0f, 1e-6f);
        }

        Assert.Equal(Vector2.One, left.Vertices[^1].TexCoord);
        Assert.Equal(new Vector2(1f, 0f), right.Vertices[segments].TexCoord);
        Assert.All(left.Vertices, vertex => Assert.Equal(-1f, vertex.Tangent.W));
    }

    [Fact]
    public void CreateTile_UsesUpwardWindingAndPopulatesMeshAttributes()
    {
        var mesh = OutdoorTerrain.CreateTile(0d, 0d, 2f, 1, (_, _) => 3f);
        Vector3 a = mesh.Vertices[(int)mesh.Indices[0]].Position;
        Vector3 b = mesh.Vertices[(int)mesh.Indices[1]].Position;
        Vector3 c = mesh.Vertices[(int)mesh.Indices[2]].Position;
        Vector3 faceNormal = Vector3.Cross(b - a, c - a);

        Assert.True(faceNormal.Y > 0f);
        Assert.All(mesh.Vertices, vertex =>
        {
            Assert.Equal(Vector3.UnitY, vertex.Normal);
            Assert.Equal(Vector3.UnitX, new Vector3(vertex.Tangent.X, vertex.Tangent.Y, vertex.Tangent.Z));
            Assert.True(float.IsFinite(vertex.TexCoord.X) && float.IsFinite(vertex.TexCoord.Y));
        });
        Assert.Equal(6, mesh.Indices.Length);
        Assert.Equal((uint)mesh.Indices.Length, mesh.Lods[0].IndexCount);
        Assert.Equal(new Vector3(0f, 3f, 0f), mesh.Bounds.Min);
        Assert.Equal(new Vector3(2f, 3f, 2f), mesh.Bounds.Max);
    }

    [Fact]
    public void CreateTile_ValidatesArgumentsAndHeightSamples()
    {
        Func<double, double, float> height = (_, _) => 0f;

        Assert.Throws<ArgumentNullException>(() => OutdoorTerrain.CreateTile(0d, 0d, 1f, 1, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => OutdoorTerrain.CreateTile(double.NaN, 0d, 1f, 1, height));
        Assert.Throws<ArgumentOutOfRangeException>(() => OutdoorTerrain.CreateTile(0d, double.PositiveInfinity, 1f, 1, height));
        Assert.Throws<ArgumentOutOfRangeException>(() => OutdoorTerrain.CreateTile(0d, 0d, 0f, 1, height));
        Assert.Throws<ArgumentOutOfRangeException>(() => OutdoorTerrain.CreateTile(0d, 0d, float.PositiveInfinity, 1, height));
        Assert.Throws<ArgumentOutOfRangeException>(() => OutdoorTerrain.CreateTile(0d, 0d, 1f, 0, height));
        Assert.Throws<ArgumentOutOfRangeException>(() => OutdoorTerrain.CreateTile(0d, 0d, 1f, int.MaxValue, height));
        Assert.Throws<InvalidOperationException>(() =>
            OutdoorTerrain.CreateTile(0d, 0d, 1f, 1, (_, _) => float.NaN));
    }
}
