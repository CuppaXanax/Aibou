using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Accessibility;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Shaders.Graph;
using Aibou.UnitTests;
using Xunit;
using static Aibou.IntegrationTests.MaterialShaderE2ETests;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class ShaderGraphE2ETests
{
    [Fact]
    public void CustomLighting_GraphAutomaticallySelectsCustomModelAndShadesPixels()
    {
        using IAibouHost host = CreateWarpHost();
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        var g = new ShaderGraphBuilder("Test/GreenCustomLighting");
        g.Surface(albedo: Vector3.Zero);
        g.CustomLighting(new Vector3(0f, 1f, 0f), Vector3.Zero);
        ShaderAsset asset = renderer.ShaderLibrary!.RegisterShaderGraph(g.Build());
        Assert.Equal(ShadingModelId.Custom, asset.DefaultShadingModel);

        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
        renderer.Scene.SunLight.Intensity = 0f;
        var mesh = content.RegisterMesh(CreateVerticalQuad(2f, 2f));
        var material = content.RegisterMaterial(new AibouMaterial
        { Name = "GreenCustomLighting", ShaderTemplate = asset.Name, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0f, 0f, 0f, 1f) } });
        renderer.Scene.AddInstance(mesh, material, Matrix4x4.Identity);
        host.RunFrames(2);
        byte[] image = ReadBackbuffer(host, out uint width, out _);
        var pixel = Pixel(image, width, (int)width / 2, (int)width / 2);
        Assert.True(pixel.G > pixel.R + 100 && pixel.G > pixel.B + 100,
            $"Expected custom green lighting, got RGB=({pixel.R},{pixel.G},{pixel.B}).");
    }

    [Fact]
    public void BuiltInAndCustomGraphs_AllPassesAndFeatureCombos_CompileWithDxc()
    {
        using var device = new D3D12RHIDevice(new D3D12RHIOptions
        {
            InitialWidth = 64,
            InitialHeight = 64,
            AdapterPreference = RHIAdapterPreference.Software
        });
        var lib = new ShaderLibrary(device, new DxcShaderCompiler(), graphEmitter: new HlslGraphEmitter());
        ShaderAsset kitchenSink = lib.RegisterShaderGraph(ShaderGraphTestGraphs.BuildKitchenSink());
        Assert.Equal(ShadingModelId.Custom, kitchenSink.DefaultShadingModel);

        (ShaderAsset Asset, ShadingModelId Model)[] targets =
        [
            (lib.FindByName(ShaderLibrary.StandardTemplateName)!, ShadingModelId.Pbr),
            (lib.FindByName(ShaderLibrary.MToonTemplateName)!, ShadingModelId.MToon),
            (lib.FindByName(ShaderLibrary.UnlitTemplateName)!, ShadingModelId.Unlit),
            (kitchenSink, ShadingModelId.Pbr),
            (kitchenSink, ShadingModelId.MToon),
            (kitchenSink, ShadingModelId.Custom),
        ];
        ShaderPassId[] passes = [ShaderPassId.ForwardMain, ShaderPassId.Transparent, ShaderPassId.ShadowCaster, ShaderPassId.RsmCaster];
        ShaderFeatureFlags[] featureSets =
        [
            ShaderFeatureFlags.None,
            ShaderFeatureFlags.Skinned | ShaderFeatureFlags.Morph | ShaderFeatureFlags.AlphaTest | ShaderFeatureFlags.DoubleSided
                | ShaderFeatureFlags.NormalMap | ShaderFeatureFlags.Emissive | ShaderFeatureFlags.MetalRoughTex,
        ];

        foreach ((ShaderAsset asset, ShadingModelId model) in targets)
        {
            Assert.NotNull(asset.Graph);
            foreach (ShaderPassId pass in passes)
            {
                foreach (ShaderFeatureFlags features in featureSets)
                {
                    var perm = ShaderPermutationKey.Normalize(features, model, asset.SupportedFeatures, pass);
                    var vsKey = new ShaderVariantKey(asset.Id, pass, ShaderStage.Vertex, perm);
                    var psKey = new ShaderVariantKey(asset.Id, pass, ShaderStage.Pixel, perm);
                    Assert.NotEmpty(lib.VariantCache.GetOrCompile(in vsKey));
                    if (pass == ShaderPassId.ShadowCaster && !perm.FeatureFlags.HasFlag(ShaderFeatureFlags.AlphaTest))
                    {
                        Assert.Throws<InvalidOperationException>(() => lib.VariantCache.GetOrCompile(in psKey));
                    }
                    else
                    {
                        Assert.NotEmpty(lib.VariantCache.GetOrCompile(in psKey));
                    }
                }
            }
        }
    }

    [Fact]
    public void FluentGraph_CheckerWithFresnelRim_RendersExpectedPixelsWithZeroSteadyStateAllocations()
    {
        using IAibouHost host = CreateWarpHost();
        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        var g = new ShaderGraphBuilder("Test/FluentChecker");
        Expr<Vector2> cell = g.Floor(g.Uv0() * g.Param("Tiling", 2f));
        Expr<float> parity = g.Step(0.5f, g.Frac((cell.X + cell.Y) * 0.5f));
        Expr<Vector3> albedo = g.Lerp(g.Param("ColorA", new Vector3(1f, 0f, 0f)), g.Param("ColorB", new Vector3(0f, 0f, 1f)), parity);
        Expr<Vector3> rim = g.Fresnel(power: 8f) * g.ThinFilm(g.Param("Thickness", 450f), g.Saturate(g.Dot(g.WorldNormal(), g.ViewDir())));
        g.Surface(albedo: albedo + rim * g.Param("RimStrength", 0.05f));
        ShaderGraph graph = g.Build();

        renderer.ShaderLibrary!.RegisterShaderGraph(graph, ShadingModelId.Unlit);
        var quadMesh = content.RegisterMesh(CreateVerticalQuad(2.4f, 2.4f));
        var matHandle = content.RegisterMaterial(new AibouMaterial
        {
            Name = "FluentChecker",
            ShaderTemplate = graph.Name,
            ShadingModel = MaterialShadingModel.Unlit
        });
        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
        renderer.Scene.AddInstance(quadMesh, matHandle, Matrix4x4.Identity);

        host.RunFrames(2);
        byte[] rgba = ReadBackbuffer(host, out uint w, out uint h);
        var pA = ProjectWorldToPixel(renderer.Scene.Camera, new Vector3(-0.6f, 0.6f, 0f), w, h);
        var pB = ProjectWorldToPixel(renderer.Scene.Camera, new Vector3(0.6f, 0.6f, 0f), w, h);
        var cA = Pixel(rgba, w, pA.X, pA.Y);
        var cB = Pixel(rgba, w, pB.X, pB.Y);
        Assert.True(cA.R > cA.B + 80, $"Expected red cell, got RGB=({cA.R},{cA.G},{cA.B})");
        Assert.True(cB.B > cB.R + 80, $"Expected blue cell, got RGB=({cB.R},{cB.G},{cB.B})");

        Assert.True(content.TryGetMaterial(matHandle, out AibouMaterial? asset));
        MaterialInstance instance = renderer.Materials!.Resolve(matHandle, asset!);
        Assert.True(instance.Template.TryGetParameterId("ColorB", out MaterialParamId colorB));
        Assert.True(instance.Template.TryGetParameterId("Thickness", out MaterialParamId thickness));
        instance.SetColor(colorB, new Vector4(0f, 1f, 0f, 0f));
        host.RunFrames(2);
        rgba = ReadBackbuffer(host, out w, out h);
        cB = Pixel(rgba, w, pB.X, pB.Y);
        Assert.True(cB.G > cB.B + 80 && cB.G > cB.R + 80, $"Expected green cell after SetColor, got RGB=({cB.R},{cB.G},{cB.B})");

        host.RunFrames(60);
        int misses = renderer.ShaderLibrary.Pipelines.MissCount;
        float t = 300f;
        AllocationGate.AssertZeroTotalAllocations(() =>
        {
            t += 1f;
            instance.SetScalar(thickness, t);
            host.RunFrames(1);
        });
        Assert.Equal(misses, renderer.ShaderLibrary.Pipelines.MissCount);
    }

    [Fact]
    public void LocalPointLight_HighMetallicSurface_ReceivesGgxSpecularHighlight()
    {
        (float Center, float Edge) metal = RenderPointLitQuad(metallic: 1f, roughness: 0.2f);
        (float Center, float Edge) plaster = RenderPointLitQuad(metallic: 0f, roughness: 1f);

        Assert.True(metal.Center > 80f, $"Expected a bright specular highlight on metal, center luma {metal.Center:F1}.");
        Assert.True(metal.Center > plaster.Center + 30f, $"Expected metal highlight ({metal.Center:F1}) brighter than rough dielectric ({plaster.Center:F1}).");
        Assert.True(metal.Center > metal.Edge + 40f, $"Expected a localized highlight: center {metal.Center:F1}, edge {metal.Edge:F1}.");
    }

    private static (float Center, float Edge) RenderPointLitQuad(float metallic, float roughness)
    {
        using IAibouHost host = CreateWarpHost();
        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        renderer.Scene.SunLight = new DirectionalLight { Direction = -Vector3.UnitY, Color = Vector3.One, Intensity = 0f, CastsShadows = false };
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Sky.IblIntensity = 0f;
        renderer.Scene.PointLights[0] = PointLight.Create(new Vector3(0f, 0f, 1f), 6f, Vector3.One, 4f);
        renderer.Scene.PointLightCount = 1;
        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);

        var quad = content.RegisterMesh(CreateVerticalQuad(2.4f, 2.4f));
        var mat = content.RegisterMaterial(new AibouMaterial
        { Name = "PointLit", Scalars = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.Metallic] = metallic, [MaterialParameterNames.Roughness] = roughness }, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.8f, 0.8f, 0.8f, 1f) } });
        renderer.Scene.AddInstance(quad, mat, Matrix4x4.Identity);

        host.RunFrames(2);
        byte[] rgba = ReadBackbuffer(host, out uint w, out uint h);
        var center = ProjectWorldToPixel(renderer.Scene.Camera, Vector3.Zero, w, h);
        var edge = ProjectWorldToPixel(renderer.Scene.Camera, new Vector3(0.9f, 0.9f, 0f), w, h);
        return (Luma(Pixel(rgba, w, center.X, center.Y)), Luma(Pixel(rgba, w, edge.X, edge.Y)));
    }

    [Fact]
    public void DoubleSidedMaterial_BackFaceNormalFlipsTowardViewer()
    {
        using IAibouHost host = CreateWarpHost();
        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Sky.IblIntensity = 0f;

        var quad = content.RegisterMesh(CreateVerticalQuad(0.9f, 0.9f));
        var twoSided = content.RegisterMaterial(new AibouMaterial { Name = "TwoSided", DoubleSided = true, CullMode = MaterialCullMode.None });
        var oneSided = content.RegisterMaterial(new AibouMaterial { Name = "OneSided", CullMode = MaterialCullMode.None });
        var left = new Vector3(-0.6f, 0f, 0f);
        var right = new Vector3(0.6f, 0f, 0f);
        renderer.Scene.AddInstance(quad, twoSided, Matrix4x4.CreateTranslation(left));
        renderer.Scene.AddInstance(quad, oneSided, Matrix4x4.CreateTranslation(right));

        // Front view: light travels toward -Z and hits the +Z face; both materials must match.
        renderer.Scene.SunLight = new DirectionalLight { Direction = -Vector3.UnitZ, Color = Vector3.One, Intensity = 2f, CastsShadows = false };
        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
        host.RunFrames(2);
        byte[] front = ReadBackbuffer(host, out uint w, out uint h);
        float frontTwo = Luma(At(front, renderer, left, w, h));
        float frontOne = Luma(At(front, renderer, right, w, h));
        Assert.True(frontTwo > 60f, $"Expected the lit front face to be bright, got luma {frontTwo:F1}.");
        Assert.True(Math.Abs(frontTwo - frontOne) <= 6f, $"Expected matching front faces: double-sided {frontTwo:F1}, one-sided {frontOne:F1}.");

        // Back view: light travels toward +Z; only the double-sided material faces it after the flip.
        renderer.Scene.SunLight.Direction = Vector3.UnitZ;
        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, -3f), Vector3.Zero);
        host.RunFrames(2);
        byte[] back = ReadBackbuffer(host, out w, out h);
        float backTwo = Luma(At(back, renderer, left, w, h));
        float backOne = Luma(At(back, renderer, right, w, h));
        Assert.True(backTwo > backOne + 40f, $"Expected the flipped back face ({backTwo:F1}) to be lit unlike the one-sided back face ({backOne:F1}).");
        Assert.InRange(Math.Abs(backTwo - frontTwo), 0f, 12f);
    }

    [Fact]
    public void TonemapModes_ProduceDistinctOutputAndAgxDesaturatesHighlights()
    {
        using IAibouHost host = CreateWarpHost();
        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        renderer.Scene.SunLight = new DirectionalLight { Direction = -Vector3.UnitZ, Color = Vector3.One, Intensity = 0f, CastsShadows = false };
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Sky.IblIntensity = 0f;
        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);

        var quad = content.RegisterMesh(CreateVerticalQuad(2f, 2f));
        var hot = content.RegisterMaterial(new AibouMaterial
        { Name = "Hot", Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0f, 0f, 0f, 1f), [MaterialParameterNames.Emissive] = new Vector4(8f, 1.2f, 0.25f, 0f) } });
        renderer.Scene.AddInstance(quad, hot, Matrix4x4.Identity);

        (byte R, byte G, byte B, byte A) Render(TonemapMode mode, float exposure)
        {
            renderer.Scene.Tonemap = mode;
            renderer.Scene.Exposure = exposure;
            host.RunFrames(2);
            byte[] rgba = ReadBackbuffer(host, out uint w, out uint h);
            return Pixel(rgba, w, (int)w / 2, (int)h / 2);
        }

        var aces = Render(TonemapMode.Aces, 1f);
        byte[] simple = ReadBackbuffer(host, out _, out _);
        // A selected filter at zero strength takes the general path without changing the grade.
        renderer.Scene.ColorBlindMode = ColorBlindMode.ProtanopiaCorrection;
        renderer.Scene.ColorBlindStrength = 0f;
        Render(TonemapMode.Aces, 1f);
        byte[] general = ReadBackbuffer(host, out _, out _);
        for (int i = 0; i < simple.Length; i++)
        {
            Assert.InRange(Math.Abs(simple[i] - general[i]), 0, 1);
        }
        renderer.Scene.ColorBlindMode = ColorBlindMode.None;
        var agx = Render(TonemapMode.AgX, 1f);
        var npr = Render(TonemapMode.NprGraphic, 1f);
        var agxDim = Render(TonemapMode.AgX, 0.1f);

        static int Diff((byte R, byte G, byte B, byte A) a, (byte R, byte G, byte B, byte A) b) =>
            Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
        static float Saturation((byte R, byte G, byte B, byte A) p)
        {
            int max = Math.Max(p.R, Math.Max(p.G, p.B));
            int min = Math.Min(p.R, Math.Min(p.G, p.B));
            return max == 0 ? 0f : (max - min) / (float)max;
        }

        string desc = $"ACES=({aces.R},{aces.G},{aces.B}) AgX=({agx.R},{agx.G},{agx.B}) NPR=({npr.R},{npr.G},{npr.B})";
        Assert.True(Diff(aces, agx) > 12, desc);
        Assert.True(Diff(aces, npr) > 12, desc);
        Assert.True(Diff(agx, npr) > 12, desc);
        Assert.True(aces.R > aces.B && agx.R > agx.B && npr.R > npr.B, desc);
        Assert.True(Saturation(agx) < Saturation(aces), desc);
        Assert.True(Luma(agxDim) + 30f < Luma(agx), $"Expected scene exposure to darken AgX output: {Luma(agxDim):F1} vs {Luma(agx):F1}.");
    }

    private static (byte R, byte G, byte B, byte A) At(byte[] rgba, RendererSubsystem renderer, Vector3 world, uint w, uint h)
    {
        var p = ProjectWorldToPixel(renderer.Scene.Camera, world, w, h);
        return Pixel(rgba, w, p.X, p.Y);
    }
}
