using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering;
using Aibou.Rendering.Dispatch;
using Aibou.Rendering.Materials;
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
    public void MorphDeltaBuffer_RetainsTargetsBeyondEightForDrawTimeSelection()
    {
        var targets = new AibouMorphTarget[11];
        for (int i = 0; i < targets.Length; i++)
        {
            targets[i] = new AibouMorphTarget { PositionDeltas = [new Vector3(i + 1, 0, 0)] };
        }

        var mesh = new AibouMesh { Vertices = [new AibouVertex()], MorphTargets = targets };
        Vector4[] packed = MorphDeltaBufferBuilder.Pack(mesh);
        Assert.Equal(22, packed.Length);
        Assert.Equal(new Vector4(11f, 0f, 0f, 0f), packed[20]);
    }

    [Fact]
    public void MorphPages_PreserveEveryActiveTargetAndDoNotOverwriteAdjacentInstances()
    {
        var current = new float[32];
        var previous = new float[32];
        for (int i = 1; i <= 17; i++)
        {
            current[i] = i * 0.01f;
        }

        previous[29] = -0.9f;
        current[31] = 1f;
        var records = new ObjectDataBlock[2];
        int count = records.Length;
        FrameObjectUploader.StageMorphs(ref records, 0, ref count, current, previous, 30);
        FrameObjectUploader.StageMorphs(ref records, 1, ref count, previous, current, 32);

        Assert.Equal(18u, records[0].ActiveMorphCount);
        Assert.Equal(19u, records[1].ActiveMorphCount);
        Assert.Equal(1u, records[0].MorphIndices0.X);
        Assert.Equal(8u, records[0].MorphIndices1.W);
        ref var firstPage = ref records[records[0].MorphPageBase];
        Assert.Equal(9u, firstPage.MorphIndices0.X);
        Assert.Equal(16u, firstPage.MorphIndices1.W);
        ref var lastPage = ref records[records[0].MorphPageBase + 1];
        Assert.Equal(current[17], lastPage.MorphWeightsCurr0.X);
        Assert.Equal(29u, lastPage.MorphIndices0.Y);
        Assert.Equal(-0.9f, lastPage.MorphWeightsPrev0.Y);
        Assert.Equal(0f, lastPage.MorphWeightsCurr0.Y);
        ref var secondInstance = ref records[records[1].MorphPageBase + 1];
        Assert.Equal(-0.9f, secondInstance.MorphWeightsCurr0.Y);
        Assert.Equal(31u, secondInstance.MorphIndices0.Z);
        Assert.Equal(1f, secondInstance.MorphWeightsPrev0.Z);
    }

    [Fact]
    public void OutlineUsesSmoothedNormalBufferAndPreservesZeroVertexColor()
    {
        Assert.True(GeneratedShaderRegistry.TryGetSource("Hlsl/Passes/Outline.hlsl", out string outline));
        Assert.True(GeneratedShaderRegistry.TryGetSource("Hlsl/Aibou/VertexFactory.hlsli", out string vertex));
        Assert.Contains("smoothedNormals[vertexId]", outline, StringComparison.Ordinal);
        Assert.Contains("EvaluateMorphs(", outline, StringComparison.Ordinal);
        Assert.Contains("morphDeltas[offset]", vertex, StringComparison.Ordinal);
        Assert.Contains("output.IndirectColor", outline, StringComparison.Ordinal);
        Assert.Contains("o.Color = input.Color", vertex, StringComparison.Ordinal);
        Assert.DoesNotContain("input.Color.x == 0.0", vertex, StringComparison.Ordinal);
        Assert.Equal(Vector4.One, new AibouVertex().Color);
        Assert.Equal(Vector4.Zero, new AibouVertex { Color = Vector4.Zero }.Color);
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

    [Fact]
    public void FaceShadowAndDepthRim_UseViewBoundedSamplingAndPerInstanceLightDirection()
    {
        var scene = new RenderScene();
        uint id = scene.AddInstance(default, default, Matrix4x4.Identity);
        Span<RenderInstance> instances = scene.GetInstancesSpan();
        Assert.Equal(Vector3.Zero, instances[0].FaceLightDirectionOverride);
        instances[0].FaceLightDirectionOverride = new Vector3(1f, 0f, 2f);
        Assert.True(scene.TryGetInstance(id, out var inst));
        Assert.Equal(new Vector3(1f, 0f, 2f), inst.FaceLightDirectionOverride);
        Assert.True(GeneratedShaderRegistry.TryGetSource("Hlsl/Aibou/Lighting/MToon.hlsli", out string mtoon));
        Assert.True(GeneratedShaderRegistry.TryGetSource("Hlsl/Aibou/Bindings.hlsli", out string bindings));
        Assert.Contains("FaceLightDirection", mtoon, StringComparison.Ordinal);
        Assert.Contains("DepthRimParams.x", mtoon, StringComparison.Ordinal);
        Assert.Contains("DepthRimParams.y", mtoon, StringComparison.Ordinal);
        Assert.Contains("ViewportRect", bindings, StringComparison.Ordinal);
    }
}
