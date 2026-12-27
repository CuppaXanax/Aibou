using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.Shaders.Graph;
using Aibou.RHI.WebGpu;
using Aibou.Shaders;
using Xunit;

namespace Aibou.UnitTests;

public sealed class BuiltInMaterialShaderCatalogTests
{
    private static readonly (ShaderPassId Id, string Path, string Vertex, string Pixel, string Mesh, string? Amplification, ShaderFeature RequiredFeature)[] ExpectedPasses =
    [
        (ShaderPassId.ForwardMain, "Passes/ForwardMain", "MainVS", "MainPS", "MainMS", null, ShaderFeature.None),
        (ShaderPassId.Transparent, "Passes/Transparent", "MainVS", "TransparentPS", "MainMS", null, ShaderFeature.None),
        (ShaderPassId.ShadowCaster, "Passes/ShadowCaster", "ShadowVS", "ShadowAlphaPS", "MainMS", null, ShaderFeature.None),
        (ShaderPassId.DepthPrePass, "Passes/DepthPrePass", "DepthVS", "DepthPS", "MainMS", null, ShaderFeature.None),
        (ShaderPassId.RsmCaster, "Passes/RsmCaster", "RsmVS", "RsmPS", "MainMS", null, ShaderFeature.None),
        (ShaderPassId.MeshletForward, "Passes/MeshletForward", "MainVS", "MainPS", "MainMS", "MainAS", ShaderFeature.MeshShaders),
        (ShaderPassId.Outline, "Passes/Outline", "OutlineVS", "OutlinePS", "MainMS", null, ShaderFeature.None)
    ];

    [Fact]
    public void RuntimeAndCatalogShareBuiltInPassesAndSurfaceSelection()
    {
        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions { Bridge = new NullWebGpuBridge() });
        var runtime = new ShaderLibrary(device, new PrecompiledWgslShaderCompiler(), graphEmitter: new WgslGraphEmitter());
        BuiltInMaterialShaderCatalog catalog = BuiltInMaterialShaderCatalog.Create(new WgslGraphEmitter());
        (string Name, ShadingModelId ShadingModel, string SurfacePath)[] expectedAssets =
        [
            (ShaderLibrary.StandardTemplateName, ShadingModelId.Pbr, "Generated/Aibou_Standard"),
            (ShaderLibrary.MToonTemplateName, ShadingModelId.MToon, "Generated/Aibou_MToon"),
            (ShaderLibrary.UnlitTemplateName, ShadingModelId.Unlit, "Generated/Aibou_Unlit")
        ];

        Assert.Equal(expectedAssets.Length, catalog.Shaders.Count);
        foreach ((string name, ShadingModelId shadingModel, string surfacePath) in expectedAssets)
        {
            ShaderAsset runtimeAsset = Assert.IsType<ShaderAsset>(runtime.FindByName(name));
            ShaderAsset catalogAsset = Assert.Single(catalog.Shaders, shader => shader.Name == name);
            Assert.Equal(shadingModel, runtimeAsset.DefaultShadingModel);
            Assert.Equal(runtimeAsset.DefaultShadingModel, catalogAsset.DefaultShadingModel);
            Assert.Equal(surfacePath, runtimeAsset.SurfacePath);
            Assert.Equal(runtimeAsset.SurfacePath, catalogAsset.SurfacePath);
            Assert.Equal(
                ShaderFeatureFlags.Skinned |
                ShaderFeatureFlags.Morph |
                ShaderFeatureFlags.AlphaTest |
                ShaderFeatureFlags.DoubleSided |
                ShaderFeatureFlags.NormalMap |
                ShaderFeatureFlags.Emissive |
                ShaderFeatureFlags.MetalRoughTex |
                ShaderFeatureFlags.StandardPbr |
                ShaderFeatureFlags.SimplePoints |
                ShaderFeatureFlags.LitToon |
                ShaderFeatureFlags.Deferred,
                runtimeAsset.SupportedFeatures);
            Assert.Equal(runtimeAsset.SupportedFeatures, catalogAsset.SupportedFeatures);

            foreach (var expected in ExpectedPasses)
            {
                ShaderPassSource runtimePass = Assert.IsType<ShaderPassSource>(runtimeAsset.GetPass(expected.Id));
                ShaderPassSource catalogPass = Assert.IsType<ShaderPassSource>(catalogAsset.GetPass(expected.Id));
                Assert.NotNull(catalogAsset.GetProgramReference(expected.Id));
                Assert.Same(runtimePass, catalogPass);
                Assert.Equal(expected.Path, runtimePass.LogicalPath);
                Assert.Equal(expected.Vertex, runtimePass.VertexEntryPoint);
                Assert.Equal(expected.Pixel, runtimePass.PixelEntryPoint);
                Assert.Equal(expected.Mesh, runtimePass.MeshEntryPoint);
                Assert.Equal(expected.Amplification, runtimePass.AmplificationEntryPoint);
                Assert.Equal(expected.RequiredFeature, runtimePass.RequiredFeatures);

                Assert.True(runtimePass.Supports(RHIShaderTarget.Hlsl6_6));
                Assert.Equal($"Hlsl/{expected.Path}.hlsl", runtimePass.ResolvePath(RHIShaderTarget.Hlsl6_6));
                Assert.True(runtimePass.Supports(new RHIShaderTarget(RHIShaderLanguage.Hlsl, "6_4")) == (expected.RequiredFeature == ShaderFeature.None));
                Assert.True(runtimePass.Supports(RHIShaderTarget.Wgsl) == (expected.RequiredFeature == ShaderFeature.None));
                if (expected.RequiredFeature != ShaderFeature.None)
                {
                    Assert.Throws<NotSupportedException>(() => runtimePass.ResolvePath(RHIShaderTarget.Wgsl));
                }
                else
                {
                    Assert.Equal($"Wgsl/{expected.Path}.wgsl", runtimePass.ResolvePath(RHIShaderTarget.Wgsl));
                }
            }

            Assert.Null(runtimeAsset.GetPass(ShaderPassId.Count));
            Assert.Null(catalogAsset.GetPass(ShaderPassId.Count));
        }
    }
}
