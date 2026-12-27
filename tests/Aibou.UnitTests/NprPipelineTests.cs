using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering;
using Aibou.Rendering.Dispatch;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders.Modules.Lighting;
using Aibou.Rendering.Shaders.Passes;
using Aibou.Shaders;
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
        ref ObjectMorphBlock Page(int instance, int page) =>
            ref System.Runtime.CompilerServices.Unsafe.As<ObjectDataBlock, ObjectMorphBlock>(
                ref records[records[instance].MorphPageBase + page]);
        Assert.Equal(1u, Page(0, 0).MorphIndices0.X);
        Assert.Equal(8u, Page(0, 0).MorphIndices1.W);
        ref var firstPage = ref Page(0, 1);
        Assert.Equal(9u, firstPage.MorphIndices0.X);
        Assert.Equal(16u, firstPage.MorphIndices1.W);
        ref var lastPage = ref Page(0, 2);
        Assert.Equal(current[17], lastPage.MorphWeightsCurr0.X);
        Assert.Equal(29u, lastPage.MorphIndices0.Y);
        Assert.Equal(-0.9f, lastPage.MorphWeightsPrev0.Y);
        Assert.Equal(0f, lastPage.MorphWeightsCurr0.Y);
        ref var secondInstance = ref Page(1, 2);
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
        Assert.Contains("LoadDepthRimParams(extra).x", mtoon, StringComparison.Ordinal);
        Assert.Contains("LoadDepthRimParams(extra).y", mtoon, StringComparison.Ordinal);
        Assert.Contains("ViewportRect", bindings, StringComparison.Ordinal);
    }

    [Fact]
    public void ToonScatterBand_IsZeroOnLitSideAndInDeepShadow_AndLivesPastTheTerminator()
    {
        const float shift = 0f, toony = 0.9f;
        Assert.Equal(0f, ToonSubsurfaceModule.ToonScatterBand(1f, shift, toony, 0.5f), 5);
        Assert.Equal(0f, ToonSubsurfaceModule.ToonScatterBand(-1f, shift, toony, 0.5f), 5);
        Assert.Equal(0f, ToonSubsurfaceModule.ToonScatterBand(-0.15f, shift, toony, 0f), 5);
        float band = ToonSubsurfaceModule.ToonScatterBand(-0.15f, shift, toony, 0.5f);
        Assert.True(band > 0.5f, $"band {band}");
        Assert.True(ToonSubsurfaceModule.ToonStep(-0.15f, shift, toony) < 0.01f);
    }

    [Fact]
    public void ProfileScatterBand_WidensChannelsByDiffusionRadius()
    {
        ToonSubsurfaceSettings skin = ToonSubsurfaceSettings.FromProfile(ToonDiffusionProfile.Skin);
        ToonSubsurfaceSettings fur = ToonSubsurfaceSettings.FromProfile(ToonDiffusionProfile.Fur);
        const float curvature = 12f, nDotL = -0.12f;
        Float3 skinWidths = ToonSubsurfaceModule.ProfileWidths(ToFloat3(skin.RadiusMillimeters), curvature);
        Float3 skinBand = ToonSubsurfaceModule.ProfileScatterBand(nDotL, 0f, 0.9f, skinWidths, 1f);
        Float3 furBand = ToonSubsurfaceModule.ProfileScatterBand(nDotL, 0f, 0.9f,
            ToonSubsurfaceModule.ProfileWidths(ToFloat3(fur.RadiusMillimeters), curvature), 1f);
        Assert.True(skinBand.x > skinBand.y && skinBand.y > skinBand.z, $"skin {skinBand.x} {skinBand.y} {skinBand.z}");
        Assert.True(furBand.z > furBand.x, $"fur {furBand.x} {furBand.z}");
        Float3 flat = ToonSubsurfaceModule.ProfileScatterBand(nDotL, 0f, 0.9f,
            ToonSubsurfaceModule.ProfileWidths(ToFloat3(skin.RadiusMillimeters), 0f), 1f);
        Assert.Equal(0f, flat.x + flat.y + flat.z, 5);
        Float3 sharp = ToonSubsurfaceModule.ProfileScatterBand(nDotL, 0f, 0.9f, skinWidths, 4f);
        Assert.True(sharp.y < skinBand.y);
    }

    [Fact]
    public void Transmission_OnlyReachesViewerLookingThroughTowardTheLight_AndAttenuatesPerChannel()
    {
        Float3 n = new Float3(0f, 0f, 1f);
        Float3 l = new Float3(0f, 0f, -1f);
        Assert.Equal(1f, ToonSubsurfaceModule.TransmissionLobe(n, n, l, 0f, 4f), 4);
        Assert.Equal(0f, ToonSubsurfaceModule.TransmissionLobe(n, n, n, 0f, 4f), 4);
        Assert.True(ToonSubsurfaceModule.ToonBand(0.9f, 0.9f) > 0.99f);
        Assert.True(ToonSubsurfaceModule.ToonBand(0.1f, 0.9f) < 0.01f);

        Float3 t = ToonSubsurfaceModule.ProfileTransmittance(new Float3(36f, 14f, 7f), 0.01f);
        Assert.Equal(MathF.Exp(-10f / 36f), t.x, 4);
        Assert.True(t.x > t.y && t.y > t.z);
        Assert.Equal(1f, ToonSubsurfaceModule.ProfileTransmittance(new Float3(36f, 14f, 7f), 0f).z, 5);
        Assert.Equal(0f, ToonSubsurfaceModule.EstimateCurvature(n, new Float3(0f)));
    }

    [Fact]
    public void ToonSubsurfaceSettings_SanitizeAndUploadThroughObjectData()
    {
        var wild = new ToonSubsurfaceSettings
        {
            ScatterColor = new Vector3(-1f, 2f, float.NaN),
            Strength = 99f,
            Thickness = float.PositiveInfinity,
            RadiusMillimeters = new Vector3(0f, 5f, 5000f),
            Falloff = 0f,
            TransmissionFocus = 0f
        }.Sanitized();
        Assert.Equal(new Vector3(0f, 2f, 0f), wild.ScatterColor);
        Assert.Equal(4f, wild.Strength);
        Assert.Equal(1f, wild.Thickness);
        Assert.Equal(new Vector3(0.01f, 5f, 1000f), wild.RadiusMillimeters);
        Assert.Equal(0.25f, wild.Falloff);
        Assert.Equal(1f, wild.TransmissionFocus);

        Assert.True(GeneratedShaderRegistry.TryGetSource("Hlsl/Aibou/Lighting/ToonSubsurface.hlsli", out string hlsl));
        Assert.True(GeneratedShaderRegistry.TryGetSource("Wgsl/Aibou/Lighting/ToonSubsurface.wgsli", out string wgsl));
        foreach (string fn in new[] { "ToonScatterBand", "ProfileScatterBand", "TransmissionLobe", "ProfileTransmittance", "EstimateCurvature" })
        {
            Assert.Contains(fn, hlsl, StringComparison.Ordinal);
            Assert.Contains(fn, wgsl, StringComparison.Ordinal);
        }

        Assert.True(GeneratedShaderRegistry.TryGetSource("Hlsl/Aibou/Lighting/MToon.hlsli", out string mtoon));
        Assert.Contains("ShadeMToonUnlitSurface", mtoon, StringComparison.Ordinal);
        Assert.Contains("ToonSubsurfaceProfile", mtoon, StringComparison.Ordinal);
        Assert.Contains("SampleShadowCascade", mtoon, StringComparison.Ordinal);
        string main = ShaderGraphTestEmitters.WgslSources.MainScene;
        Assert.Contains("ShadeMToonUnlitSurface", main, StringComparison.Ordinal);
        Assert.Contains("ToonShadingParams", main, StringComparison.Ordinal);
    }

    [Fact]
    public void OutlineMinimumPixelWidth_WidensOnlySubPixelHullsAlongTheProjectedNormal()
    {
        var viewport = new Float2(1000f, 1000f);
        var baseClip = new Float4(0f, 0f, 0.5f, 1f);
        Float2 widen = OutlineShader.MinimumWidthOffset(baseClip, new Float4(0.001f, 0f, 0.5f, 1f), new Float2(1f, 0f), viewport, 2f);
        Assert.Equal(0.003f, widen.x, 6);
        Assert.Equal(0f, widen.y, 6);

        Assert.Equal(0f, OutlineShader.MinimumWidthOffset(baseClip, new Float4(0.01f, 0f, 0.5f, 1f), new Float2(1f, 0f), viewport, 2f).x);
        Assert.Equal(0f, OutlineShader.MinimumWidthOffset(baseClip, new Float4(0.001f, 0f, 0.5f, 1f), new Float2(1f, 0f), viewport, 0f).x);

        Assert.True(GeneratedShaderRegistry.TryGetSource("Hlsl/Passes/Outline.hlsl", out string hlsl));
        Assert.True(GeneratedShaderRegistry.TryGetSource("Wgsl/Passes/Outline.wgsl", out string wgsl));
        Assert.Contains("MinimumWidthOffset", hlsl, StringComparison.Ordinal);
        Assert.Contains("MinimumWidthOffset", wgsl, StringComparison.Ordinal);
        Assert.Contains("LoadHairOverlayParams(extra).w", hlsl, StringComparison.Ordinal);
    }

    private static Float3 ToFloat3(Vector3 v) => new Float3(v.X, v.Y, v.Z);
}
