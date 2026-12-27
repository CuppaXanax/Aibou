using System.Collections.Immutable;
using System.Numerics;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Materials;
using Aibou.RHI.Shaders.Graph;
using Aibou.RHI.WebGpu;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class ShaderGraphTests
{
    [Fact]
    public void RHIHosts_RegisterTheirOwnGraphEmitters()
    {
        using IAibouHost web = AibouHostBuilder.Create().UseWebGpuRHI(o => o.Bridge = new NullWebGpuBridge()).Build();
        Assert.IsType<WgslGraphEmitter>(web.Services.GetRequiredService<IShaderGraphEmitter>());

        if (OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            using IAibouHost windows = AibouHostBuilder.Create().UseD3D12RHI().Build();
            Assert.IsType<HlslGraphEmitter>(windows.Services.GetRequiredService<IShaderGraphEmitter>());
        }
    }

    private static ShaderGraph BuildSpecGraph(float tiling = 4f)
    {
        var g = new ShaderGraphBuilder("Test/Spec");
        var uv = g.Uv0() * g.Param("Tiling", tiling);
        var albedo = g.Sample("BaseColor", uv) * g.Param("Tint", Color4.White);
        var rim = g.Fresnel(power: 3f) * g.Param("RimColor", new Vector3(0.2f, 0.8f, 1f));
        g.Surface(albedo: albedo.Rgb, roughness: 0.35f, emissive: rim);
        return g.Build();
    }

    [Fact]
    public void FluentBuilder_SpecExample_BuildsParameterTableAndDualSource()
    {
        ShaderGraph graph = BuildSpecGraph();

        Assert.True(graph.TryGetParameter("Tiling", out ShaderGraphParameter? tiling));
        Assert.Equal(ShaderValueType.Float, tiling!.ValueType);
        Assert.Equal(4f, tiling.DefaultValue.X);
        Assert.True(graph.TryGetParameter("Tint", out ShaderGraphParameter? tint));
        Assert.Equal(ShaderValueType.Float4, tint!.ValueType);
        Assert.True(graph.TryGetParameter("RimColor", out ShaderGraphParameter? rimColor));
        Assert.Equal(ShaderValueType.Float3, rimColor!.ValueType);
        Assert.Equal(0, rimColor.CustomOffset % 4);
        Assert.True(graph.TryGetParameter("BaseColor", out ShaderGraphParameter? texture));
        Assert.True(texture!.IsTexture);
        Assert.Equal(MaterialTextureSlot.BaseColor, texture.TextureSlot);

        ShaderGraphCompilation compilation = ShaderGraphTestEmitters.Compile(graph);
        Assert.Contains("SurfaceOutput EvaluateSurface(SurfaceInput i)", compilation.Hlsl, StringComparison.Ordinal);
        Assert.Contains("fn EvaluateSurface(i : SurfaceInput) -> SurfaceOutput", compilation.Wgsl, StringComparison.Ordinal);
        Assert.Contains("float2 v0 =", compilation.Hlsl, StringComparison.Ordinal);
        Assert.Contains("let v0 : vec2<f32> =", compilation.Wgsl, StringComparison.Ordinal);
        Assert.Contains("AibouFresnel(", compilation.Hlsl, StringComparison.Ordinal);
        Assert.Contains("AibouFresnel(", compilation.Wgsl, StringComparison.Ordinal);
        Assert.Contains("AibouSampleBaseColorTexture(", compilation.Wgsl, StringComparison.Ordinal);
        Assert.DoesNotContain("float3", compilation.Wgsl, StringComparison.Ordinal);
        Assert.DoesNotContain("vec3<f32>", compilation.Hlsl, StringComparison.Ordinal);
    }

    [Fact]
    public void Compiler_RemovesDeadNodesAndUnusedParameters()
    {
        var g = new ShaderGraphBuilder("Test/Dce");
        Expr<float> unused = g.Sin(g.Time() * g.Param("UnusedSpeed", 2f));
        Expr<Vector3> color = g.Param("Color", new Vector3(1f, 0f, 0f));
        g.Surface(albedo: color);
        ShaderGraph graph = g.Build();

        ShaderGraphCompilation compilation = ShaderGraphTestEmitters.Compile(graph);

        Assert.DoesNotContain(unused.Port.Node, compilation.LiveNodes);
        Assert.Equal(graph.Output, compilation.LiveNodes[^1]);
        Assert.False(graph.TryGetParameter("UnusedSpeed", out _));
        Assert.Single(graph.Parameters);
        Assert.DoesNotContain("sin(", compilation.Hlsl, StringComparison.Ordinal);
        Assert.DoesNotContain("sin(", compilation.Wgsl, StringComparison.Ordinal);
    }

    [Fact]
    public void Builder_RejectsTypeErrorsAndForeignExpressions()
    {
        var g = new ShaderGraphBuilder("Test/Types");
        Expr<Vector3> n = g.WorldNormal();
        Assert.Throws<ArgumentException>(() => g.Swizzle<Vector3, Vector4>(n, "xy"));
        Assert.Throws<ShaderGraphException>(() => g.Swizzle<Vector3, float>(n, "w"));

        _ = g.Param("Speed", 1f);
        Assert.Throws<ShaderGraphException>(() => g.Param("Speed", Vector3.One));

        var other = new ShaderGraphBuilder("Test/Other");
        Assert.Throws<InvalidOperationException>(() => g.Normalize(other.ViewDir()));

        Assert.Throws<InvalidOperationException>(() => g.Build());
    }

    [Fact]
    public void CreateFromNodes_RejectsMistypedNodesAndCycles()
    {
        static ImmutableArray<ShaderPort> Ports(params int[] ids)
        {
            var b = ImmutableArray.CreateBuilder<ShaderPort>(ids.Length);
            foreach (int id in ids)
            {
                b.Add(id < 0 ? ShaderPort.None : new ShaderPort(new ShaderNodeId(id)));
            }
            return b.MoveToImmutable();
        }

        ImmutableArray<ShaderPort> surface = Ports(2, -1, -1, -1, -1, -1, -1, -1, -1);
        ShaderNode[] mistyped =
        [
            new(new ShaderNodeId(0), ShaderNodeKind.Constant, ShaderValueType.Float, inlineConstant: new Vector4(1f)),
            new(new ShaderNodeId(1), ShaderNodeKind.WorldNormal, ShaderValueType.Float3),
            new(new ShaderNodeId(2), ShaderNodeKind.Dot, ShaderValueType.Float3, Ports(0, 1)),
            new(new ShaderNodeId(3), ShaderNodeKind.OutputSurface, ShaderValueType.Void, surface),
        ];
        ShaderGraph graph = ShaderGraph.Create("Test/Mistyped", mistyped);
        ShaderGraphException typeError = Assert.Throws<ShaderGraphException>(() => ShaderGraphTestEmitters.Compile(graph));
        Assert.Equal(new ShaderNodeId(2), typeError.Node);

        ShaderNode[] cyclic =
        [
            new(new ShaderNodeId(0), ShaderNodeKind.Add, ShaderValueType.Float3, Ports(1, 1)),
            new(new ShaderNodeId(1), ShaderNodeKind.Normalize, ShaderValueType.Float3, Ports(0)),
            new(new ShaderNodeId(2), ShaderNodeKind.OutputSurface, ShaderValueType.Void, Ports(1, -1, -1, -1, -1, -1, -1, -1, -1)),
        ];
        Assert.Throws<ShaderGraphException>(() => ShaderGraph.Create("Test/Cycle", cyclic));
    }

    [Fact]
    public void ContentHash_IsDeterministicAndSensitiveToChanges()
    {
        ShaderGraph a = BuildSpecGraph();
        ShaderGraph b = BuildSpecGraph();
        ShaderGraph c = BuildSpecGraph(tiling: 8f);

        Assert.Equal(a.ContentHash, b.ContentHash);
        Assert.NotEqual(a.ContentHash, c.ContentHash);
        Assert.Equal(ShaderGraphTestEmitters.Compile(a).Hlsl, ShaderGraphTestEmitters.Compile(b).Hlsl);
        Assert.Equal(ShaderGraphTestEmitters.Compile(a).Wgsl, ShaderGraphTestEmitters.Compile(b).Wgsl);
        Assert.Equal(BuiltInShaderGraphs.StandardPbr().ContentHash, BuiltInShaderGraphs.StandardPbr().ContentHash);
    }

    [Fact]
    public void BuiltInGraphs_EmitDistinctSourcesAndUseAllMaterialTextureSlots()
    {
        ShaderGraphCompilation standard = ShaderGraphTestEmitters.Compile(BuiltInShaderGraphs.StandardPbr());
        ShaderGraphCompilation mtoon = ShaderGraphTestEmitters.Compile(BuiltInShaderGraphs.MToon());
        ShaderGraphCompilation unlit = ShaderGraphTestEmitters.Compile(BuiltInShaderGraphs.Unlit());

        string[] wgsl = [standard.Wgsl, mtoon.Wgsl, unlit.Wgsl];
        Assert.Equal(3, wgsl.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(3, new[] { standard.Hlsl, mtoon.Hlsl, unlit.Hlsl }.Distinct(StringComparer.Ordinal).Count());

        foreach (ShaderGraphCompilation lit in new[] { standard, mtoon })
        {
            foreach (string slot in new[] { "BaseColor", "Normal", "MetalRough", "Emissive" })
            {
                Assert.Contains($"AibouSample{slot}Texture(", lit.Wgsl, StringComparison.Ordinal);
            }
            foreach (string field in new[] { "BaseTex", "NormalTex", "MetalRoughTex", "EmissiveTex" })
            {
                Assert.Contains($"i.Material.{field}", lit.Hlsl, StringComparison.Ordinal);
            }
        }
        Assert.Contains("AibouSampleEmissiveTexture(", unlit.Wgsl, StringComparison.Ordinal);
        Assert.Contains("s.ShadeColor", mtoon.Wgsl, StringComparison.Ordinal);
        Assert.DoesNotContain("s.ShadeColor", standard.Wgsl, StringComparison.Ordinal);
    }

    [Fact]
    public void KitchenSinkGraph_EveryNodeKindEmitsInBothLanguages()
    {
        ShaderGraph graph = ShaderGraphTestGraphs.BuildKitchenSink();
        var used = new HashSet<ShaderNodeKind>();
        foreach (ShaderNode node in graph.Nodes)
        {
            used.Add(node.Kind);
        }
        foreach (ShaderNodeKind kind in Enum.GetValues<ShaderNodeKind>())
        {
            if (kind is ShaderNodeKind.AffineUv0 or ShaderNodeKind.SampleThreePoint or
                ShaderNodeKind.SceneColor or ShaderNodeKind.SceneDepth or ShaderNodeKind.ScreenResolution or
                ShaderNodeKind.Saturation or ShaderNodeKind.Contrast or ShaderNodeKind.OutputColor)
            {
                continue;
            }

            Assert.Contains(kind, used);
        }

        ShaderGraphCompilation compilation = ShaderGraphTestEmitters.Compile(graph);
        Assert.Equal(graph.Nodes.Length, compilation.LiveNodes.Length);
        Assert.Contains("(i.ScreenPos.xy - ViewportRect.xy) / max(ViewportRect.zw, float2(1.0, 1.0))", compilation.Hlsl, StringComparison.Ordinal);
        Assert.Contains("(i.ScreenPos.xy - frameConst.ViewportRect.xy) / max(frameConst.ViewportRect.zw, vec2<f32>(1.0, 1.0))", compilation.Wgsl, StringComparison.Ordinal);
        Assert.Contains("EvaluateLocalLightsToon(", compilation.Hlsl, StringComparison.Ordinal);
        Assert.Contains("EvaluateLocalLights(", compilation.Wgsl, StringComparison.Ordinal);
        foreach (string helper in new[] { "ThinFilm", "Noise3D", "Fbm3D", "PerturbNormal" })
        {
            Assert.Contains("Aibou" + helper + "(", compilation.Hlsl, StringComparison.Ordinal);
            Assert.Contains("Aibou" + helper + "(", compilation.Wgsl, StringComparison.Ordinal);
        }
        Assert.Contains("refract(", compilation.Hlsl, StringComparison.Ordinal);
        Assert.Contains("refract(", compilation.Wgsl, StringComparison.Ordinal);
        Assert.Contains("fract(", compilation.Wgsl, StringComparison.Ordinal);
        Assert.Contains("frac(", compilation.Hlsl, StringComparison.Ordinal);
    }

    [Fact]
    public void CustomLighting_EmitsSeparateTypedStagesAndSelectsPermutation()
    {
        var g = new ShaderGraphBuilder("Test/CustomLighting");
        Expr<Vector3> tint = g.Param("LightingTint", new Vector3(1f, 0.5f, 0.25f));
        g.CustomLighting(g.SurfaceBaseColor() * tint * g.LightColor() *
            g.Saturate(g.Dot(g.SurfaceNormal(), g.LightDir())) * g.ShadowFactor(),
            g.AmbientIrradiance() * g.SurfaceOcclusion() + g.SurfaceEmissive());
        g.Surface(albedo: g.Param("Albedo", Vector3.One));
        ShaderGraph graph = g.Build();

        Assert.True(graph.HasCustomLighting);
        Assert.True(graph.TryGetParameter("LightingTint", out _));
        ShaderGraphCompilation compiled = ShaderGraphTestEmitters.Compile(graph);
        Assert.Contains("SurfaceOutput EvaluateSurface(SurfaceInput i)", compiled.Hlsl, StringComparison.Ordinal);
        Assert.Contains("CustomLightingResult EvaluateCustomLighting(", compiled.Hlsl, StringComparison.Ordinal);
        Assert.Contains("out float3 directColor, out float3 indirectColor", compiled.Hlsl, StringComparison.Ordinal);
        Assert.Contains("fn EvaluateCustomLighting(", compiled.Wgsl, StringComparison.Ordinal);
        Assert.Contains("result.DirectColor =", compiled.Hlsl, StringComparison.Ordinal);
        Assert.Contains("result.IndirectColor =", compiled.Wgsl, StringComparison.Ordinal);
        Assert.Equal(ShadingModelId.Custom, new ShaderPermutationKey(ShaderFeatureFlags.None, ShadingModelId.Custom).ShadingModelId);
        Assert.Contains("AIBOU_SHADING_CUSTOM",
            ShaderVariantCache.BuildDefineSet(new ShaderPermutationKey(ShaderFeatureFlags.None, ShadingModelId.Custom), RHIShaderTarget.Hlsl6_6));
    }

    [Fact]
    public void RetroGraph_EmitsAffineUvAndMipAwareN64Sampler()
    {
        var g = new ShaderGraphBuilder("Test/RetroThreePoint");
        Expr<Vector4> sample = g.SampleThreePoint(g.Texture("BaseColor"), g.AffineUv0());
        g.Surface(albedo: g.Swizzle<Vector4, Vector3>(sample, "xyz"));
        ShaderGraphCompilation compiled = ShaderGraphTestEmitters.Compile(g.Build());
        Assert.Contains("i.AffineTexCoord", compiled.Hlsl, StringComparison.Ordinal);
        Assert.Contains("i.AffineTexCoord", compiled.Wgsl, StringComparison.Ordinal);
        Assert.Contains("SampleThreePoint(", compiled.Hlsl, StringComparison.Ordinal);
        Assert.Contains("SampleThreePoint(", compiled.Wgsl, StringComparison.Ordinal);
        Assert.Contains("Aibou/Retro.hlsli", compiled.Hlsl, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(RHIAddressMode.Wrap, "pointWrap")]
    [InlineData(RHIAddressMode.Clamp, "pointClamp")]
    [InlineData(RHIAddressMode.Mirror, "pointMirror")]
    public void RetroGraph_RespectsN64AddressMode(RHIAddressMode mode, string sampler)
    {
        var g = new ShaderGraphBuilder("Test/RetroAddressMode");
        g.Surface(albedo: g.SampleThreePoint("BaseColor", g.Uv0(), mode).Rgb);
        ShaderGraphCompilation compiled = ShaderGraphTestEmitters.Compile(g.Build());
        Assert.Contains($", {sampler}, ", compiled.Hlsl, StringComparison.Ordinal);
        Assert.Contains($", {sampler}, ", compiled.Wgsl, StringComparison.Ordinal);
    }

    [Fact]
    public void TextureParameters_ReserveNamedSlotsBeforeAssigningGenericSlots()
    {
        var g = new ShaderGraphBuilder("Test/TextureSlots");
        g.Surface(
            albedo: g.Sample("Detail", g.Uv0()).Rgb,
            emissive: g.SampleThreePoint("BaseColor", g.Uv0()).Rgb,
            normal: g.SampleThreePoint("MetallicRoughness", g.Uv0()).Rgb,
            roughness: g.Sample("Extra", g.Uv0()).X);

        ShaderGraph graph = g.Build();
        Assert.Equal(MaterialTextureSlot.BaseColor, graph.Parameters.Single(p => p.Name == "BaseColor").TextureSlot);
        Assert.Equal(MaterialTextureSlot.Normal, graph.Parameters.Single(p => p.Name == "Detail").TextureSlot);
        Assert.Equal(MaterialTextureSlot.Emissive, graph.Parameters.Single(p => p.Name == "Extra").TextureSlot);
        Assert.Equal(MaterialTextureSlot.MetalRough, graph.Parameters.Single(p => p.Name == "MetallicRoughness").TextureSlot);

        ShaderGraphCompilation compiled = ShaderGraphTestEmitters.Compile(graph);
        Assert.Contains("i.Material.NormalTex", compiled.Hlsl, StringComparison.Ordinal);
        Assert.Contains("i.Material.EmissiveTex", compiled.Hlsl, StringComparison.Ordinal);
        Assert.Contains("SampleThreePoint(metalRoughTex", compiled.Wgsl, StringComparison.Ordinal);
    }

    [Fact]
    public void SceneDepthSampling_IsDistinctFromFragmentDepth()
    {
        var g = new ShaderGraphBuilder("Test/SceneDepthSample");
        g.Surface(albedo: g.Float3(g.SampleSceneDepth(g.ScreenUv()), g.FragmentDepth(), 0f));
        ShaderGraphCompilation compiled = ShaderGraphTestEmitters.Compile(g.Build());
        Assert.Contains("SampleSceneDepth(", compiled.Hlsl, StringComparison.Ordinal);
        Assert.Contains("SampleSceneDepth(", compiled.Wgsl, StringComparison.Ordinal);
        Assert.Contains("i.ScreenPos.z", compiled.Hlsl, StringComparison.Ordinal);
    }

    [Fact]
    public void CustomLighting_RejectsSurfaceStageLightingInput()
    {
        var g = new ShaderGraphBuilder("Test/InvalidLighting");
        g.Surface(albedo: g.LightColor());
        Assert.Throws<ShaderGraphException>(() => g.Build());
    }
}
