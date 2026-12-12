using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering;
using Aibou.Shaders.Generated;
using Xunit;

namespace Aibou.UnitTests;

public sealed class NprPipelineTests
{
    [Fact]
    public void ComputeSmoothedNormals_WeldsSplitVerticesAtSamePosition()
    {
        var mesh = new AibouMesh
        {
            Vertices =
            [
                new() { Position = Vector3.One, Normal = Vector3.UnitX },
                new() { Position = Vector3.One, Normal = Vector3.UnitY },
                new() { Position = Vector3.One, Normal = Vector3.UnitZ },
                new() { Position = Vector3.Zero, Normal = Vector3.UnitZ }
            ]
        };
        Vector3[] normals = GeometryPreprocessor.ComputeSmoothedNormals(mesh);
        Vector3 expected = Vector3.Normalize(Vector3.One);
        Assert.All(normals.AsSpan(0, 3).ToArray(), n => Assert.True(Vector3.Distance(n, expected) < 1e-5f));
        Assert.Equal(Vector3.UnitZ, normals[3]);
    }

    [Fact]
    public void MorphDeltaBuffer_InterleavesTargetMajorPositionAndNormalWithMissingDeltaFallback()
    {
        var mesh = new AibouMesh
        {
            Vertices = [new(), new()],
            MorphTargets =
            [
                new() { PositionDeltas = [Vector3.UnitX, Vector3.UnitY], NormalDeltas = [Vector3.UnitZ] },
                new() { PositionDeltas = [Vector3.UnitZ], NormalDeltas = [Vector3.UnitX, Vector3.UnitY] }
            ]
        };
        Vector4[] packed = MorphDeltaBufferBuilder.Pack(mesh);
        Assert.Equal(8, packed.Length);
        Assert.Equal(new Vector4(Vector3.UnitX, 0), packed[0]);
        Assert.Equal(new Vector4(Vector3.UnitZ, 0), packed[1]);
        Assert.Equal(Vector4.Zero, packed[3]);
        Assert.Equal(new Vector4(Vector3.UnitZ, 0), packed[4]);
        Assert.Equal(Vector4.Zero, packed[6]);
        Assert.Equal(new Vector4(Vector3.UnitY, 0), packed[7]);
    }

    [Fact]
    public void OutlineShaders_GenerateBothTargetLanguages()
    {
        Assert.True(GeneratedShaderRegistry.TryGetSource("Hlsl/Passes/Outline.hlsl", out string outlineHlsl));
        Assert.True(GeneratedShaderRegistry.TryGetSource("Wgsl/Passes/Outline.wgsl", out string outlineWgsl));
        Assert.True(GeneratedShaderRegistry.TryGetSource("Hlsl/Passes/EdgeOutline.hlsl", out string edgeHlsl));
        Assert.True(GeneratedShaderRegistry.TryGetSource("Wgsl/Passes/EdgeOutline.wgsl", out string edgeWgsl));
        Assert.Contains("OutlineVS", outlineHlsl);
        Assert.Contains("OutlinePS", outlineWgsl);
        Assert.Contains("EdgeOutlinePS", edgeHlsl);
        Assert.Contains("EdgeOutlineVS", edgeWgsl);
        Assert.DoesNotContain("Morph0 * 0.03", outlineHlsl);
    }
}
