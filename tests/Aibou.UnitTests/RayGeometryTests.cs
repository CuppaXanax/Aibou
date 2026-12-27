using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Core.Deformation;
using Aibou.Rendering.Rays;
using Xunit;

namespace Aibou.UnitTests;

public sealed class RayGeometryTests
{
    [Fact]
    public void WriteTriangles_UsesFullResolutionOrderAndTransformsNormalsAndTangentParity()
    {
        AibouMesh mesh = CreateQuadMesh();
        var surface = new RaySurface(17u, Alpha: 0.75f, AlphaCutoff: 0.25f, TwoSided: true);
        RayTriangle[] output = new RayTriangle[2];
        Matrix4x4 world = Matrix4x4.CreateScale(-2f, 1f, 1f) * Matrix4x4.CreateTranslation(4f, 0f, 0f);

        int written = RayGeometry.WriteTriangles(mesh, in world, 9u, in surface, output);

        Assert.Equal(2, written);
        Assert.Equal(0u, output[0].PrimitiveIndex);
        Assert.Equal(1u, output[1].PrimitiveIndex);
        Assert.Equal(9u, output[1].InstanceId);
        Assert.Equal(surface, output[0].Surface);
        Assert.Equal(new Vector3(4f, 0f, 0f), output[0].A.Position);
        Assert.InRange(Vector3.Distance(Vector3.Normalize(new Vector3(-0.5f, 1f, 0f)), output[0].A.Normal), 0f, 1e-6f);
        Assert.Equal(-1f, output[0].A.Tangent.W);
        Assert.Equal(new Vector3(-1f, 0f, 0f), new Vector3(
            output[0].A.Tangent.X,
            output[0].A.Tangent.Y,
            output[0].A.Tangent.Z));
    }

    [Fact]
    public void WriteTriangles_UsesPosedVerticesAndRejectsMalformedMeshes()
    {
        AibouMesh mesh = CreateQuadMesh();
        AibouVertex[] posed = mesh.Vertices.ToArray();
        posed[0].Position = new Vector3(3f, 4f, 5f);
        RayTriangle[] output = new RayTriangle[2];
        Matrix4x4 world = Matrix4x4.Identity;
        RaySurface surface = new(2u);

        RayGeometry.WriteTriangles(mesh, in world, 1u, in surface, output, posed);
        Assert.Equal(posed[0].Position, output[0].A.Position);

        AibouMesh malformed = new()
        {
            Vertices = mesh.Vertices,
            Indices = [0u, 1u, 99u]
        };
        Assert.Throws<InvalidDataException>(() => RayGeometry.WriteTriangles(malformed, in world, 1u, in surface, output));
        Assert.Throws<ArgumentException>(() => RayGeometry.WriteTriangles(mesh, in world, 1u, in surface, output, posed.AsSpan(1)));
    }

    [Fact]
    public void WritePosedVertices_AppliesMorphsAndPackedInfluencesBeyondFour()
    {
        AibouVertex vertex = new()
        {
            Position = Vector3.Zero,
            Normal = Vector3.UnitX,
            Tangent = new Vector4(Vector3.UnitY, 1f),
            BoneIndex0 = 0,
            BoneIndex1 = 1,
            BoneIndex2 = 2,
            BoneIndex3 = 3,
            BoneWeights = new Vector4(0.1f),
            Color = Vector4.One
        };
        AibouMesh mesh = new()
        {
            Vertices = [vertex],
            SkinInfluences =
            [
                new AibouSkinInfluence { BoneIndex = 4, Weight = 0.6f }
            ],
            SkinInfluenceRanges =
            [
                new AibouSkinInfluenceRange { Offset = 0, Count = 1 }
            ],
            MorphTargets =
            [
                new AibouMorphTarget
                {
                    PositionDeltas = [Vector3.UnitX],
                    NormalDeltas = [Vector3.UnitY]
                }
            ]
        };
        Matrix4x4[] bones =
        [
            Matrix4x4.CreateTranslation(1f, 0f, 0f),
            Matrix4x4.CreateTranslation(2f, 0f, 0f),
            Matrix4x4.CreateTranslation(3f, 0f, 0f),
            Matrix4x4.CreateTranslation(4f, 0f, 0f),
            Matrix4x4.CreateTranslation(5f, 0f, 0f)
        ];
        float[] weights = [2f];
        var deformation = new DeformationFrameData(bones, bones, weights, default, default, 1);
        AibouVertex[] posed = new AibouVertex[1];

        RayGeometryPose.WritePosedVertices(mesh, in deformation, posed);

        Assert.Equal(new Vector3(6f, 0f, 0f), posed[0].Position);
        Assert.InRange(Vector3.Distance(Vector3.Normalize(new Vector3(1f, 2f, 0f)), posed[0].Normal), 0f, 1e-6f);
        Assert.Equal(Vector3.UnitY, new Vector3(posed[0].Tangent.X, posed[0].Tangent.Y, posed[0].Tangent.Z));
    }

    private static AibouMesh CreateQuadMesh()
    {
        AibouVertex[] vertices =
        [
            new()
            {
                Position = Vector3.Zero,
                Normal = Vector3.Normalize(new Vector3(1f, 1f, 0f)),
                Tangent = new Vector4(Vector3.UnitX, 1f),
                Color = Vector4.One
            },
            new()
            {
                Position = Vector3.UnitX,
                Normal = Vector3.UnitZ,
                Tangent = new Vector4(Vector3.UnitX, 1f),
                Color = Vector4.One
            },
            new()
            {
                Position = Vector3.UnitY,
                Normal = Vector3.UnitZ,
                Tangent = new Vector4(Vector3.UnitX, 1f),
                Color = Vector4.One
            },
            new()
            {
                Position = Vector3.One,
                Normal = Vector3.UnitZ,
                Tangent = new Vector4(Vector3.UnitX, 1f),
                Color = Vector4.One
            }
        ];
        return new AibouMesh
        {
            Vertices = vertices,
            Indices = [0u, 1u, 2u, 2u, 3u, 0u, 0u, 1u, 2u],
            Lods =
            [
                new MeshLod { IndexOffset = 0, IndexCount = 6 },
                new MeshLod { IndexOffset = 6, IndexCount = 3 }
            ]
        };
    }
}
