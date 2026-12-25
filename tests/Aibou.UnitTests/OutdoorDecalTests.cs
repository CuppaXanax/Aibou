using System.Numerics;
using Aibou.Rendering.Outdoors;
using Xunit;

namespace Aibou.UnitTests;

public sealed class OutdoorDecalTests
{
    [Fact]
    public void CreatePatch_ConformsToSlopedGroundAndProvidesNormalsUvsAndBounds()
    {
        var mesh = OutdoorDecal.CreatePatch(3d, -2d, new Vector2(4f, 2f), 0f, 2,
            (x, z) => (float)(2d * x - 3d * z), bias: 0f);

        Assert.Equal(9, mesh.Vertices.Length);
        Assert.Equal(24, mesh.Indices.Length);
        Assert.Equal(mesh.Indices.Length, (int)mesh.Lods[0].IndexCount);
        foreach (var vertex in mesh.Vertices)
        {
            double worldX = 3d + vertex.Position.X;
            double worldZ = -2d + vertex.Position.Z;
            Assert.InRange(System.Math.Abs(vertex.Position.Y - (2d * worldX - 3d * worldZ)), 0d, 1e-5d);
            Assert.InRange(Vector3.Distance(Vector3.Normalize(new Vector3(-2f, 1f, 3f)), vertex.Normal), 0f, 1e-5f);
            Assert.InRange(vertex.TexCoord.X, 0f, 1f);
            Assert.InRange(vertex.TexCoord.Y, 0f, 1f);
            Vector3 tangent = new(vertex.Tangent.X, vertex.Tangent.Y, vertex.Tangent.Z);
            Assert.True((Vector3.Cross(vertex.Normal, tangent) * vertex.Tangent.W).Z > 0);
            Assert.InRange(System.Math.Abs(vertex.Normal.Length() - 1f), 0f, 1e-5f);
        }

        Assert.Equal(new Vector3(-2f, 5f, -1f), mesh.Bounds.Min);
        Assert.Equal(new Vector3(2f, 19f, 1f), mesh.Bounds.Max);
        Assert.True(TriangleNormalY(mesh) > 0f);
    }

    [Fact]
    public void CreatePatch_RotatesLocalGridAndAppliesHeightBias()
    {
        var mesh = OutdoorDecal.CreatePatch(10d, 20d, new Vector2(4f, 2f), MathF.PI / 2f, 1,
            (x, z) => 5f, bias: 0.25f);

        Vector3[] positions = mesh.Vertices.Select(vertex => vertex.Position).ToArray();
        Assert.Contains(positions, position => Vector3.Distance(position, new Vector3(-1f, 5.25f, -2f)) < 1e-5f);
        Assert.Contains(positions, position => Vector3.Distance(position, new Vector3(1f, 5.25f, 2f)) < 1e-5f);
        Assert.True(Vector3.Distance(new Vector3(-1f, 5.25f, -2f), mesh.Bounds.Min) < 1e-5f);
        Assert.True(Vector3.Distance(new Vector3(1f, 5.25f, 2f), mesh.Bounds.Max) < 1e-5f);
    }

    [Fact]
    public void CreatePatch_KeepsLocalCoordinatesAtHugeWorldPositions()
    {
        const double centerX = 1e12d;
        const double centerZ = -1e12d;
        var mesh = OutdoorDecal.CreatePatch(centerX, centerZ, new Vector2(2f, 2f), 0f, 1,
            (x, z) => (float)((x - centerX) + 2d * (z - centerZ)), bias: 0f);

        Assert.Equal(new Vector3(-1f, -3f, -1f), mesh.Bounds.Min);
        Assert.Equal(new Vector3(1f, 3f, 1f), mesh.Bounds.Max);
        Assert.Contains(mesh.Vertices, vertex => vertex.Position == new Vector3(-1f, -3f, -1f));
        Assert.Contains(mesh.Vertices, vertex => vertex.Position == new Vector3(1f, 3f, 1f));
    }

    private static float TriangleNormalY(Aibou.Content.Assets.AibouMesh mesh)
    {
        Vector3 a = mesh.Vertices[mesh.Indices[0]].Position;
        Vector3 b = mesh.Vertices[mesh.Indices[1]].Position;
        Vector3 c = mesh.Vertices[mesh.Indices[2]].Position;
        return Vector3.Cross(b - a, c - a).Y;
    }
}
