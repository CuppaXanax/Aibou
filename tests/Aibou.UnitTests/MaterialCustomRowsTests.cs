using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.Materials;
using Aibou.RHI.Shaders.Graph;
using Xunit;

namespace Aibou.UnitTests;

public sealed class MaterialCustomRowsTests
{
    [Fact]
    public void MaterialRegistry_ResolvesAllCustomRowsAndCustom0Texture()
    {
        using var device = new MaterialShaderTests.CountingFakeRHIDevice();
        var library = new ShaderLibrary(device, new MaterialShaderTests.FakeShaderCompiler(),
            graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());
        var registry = new MaterialRegistry(library);

        var material = new AibouMaterial { Name = "CustomRows" };
        material.SetScalar(MaterialParameterNames.Custom0, 1.25f);
        material.SetScalar(MaterialParameterNames.Custom1, 2.5f);
        material.SetVector(MaterialParameterNames.Custom0, new Vector4(3f, 4f, 5f, 6f));
        material.SetVector(MaterialParameterNames.Custom2, new Vector4(7f, 8f, 9f, 10f));
        material.SetScalar(MaterialParameterNames.Custom3, 11f);
        var customTexture = new AssetHandle<AibouTexture>(23);
        material.SetTexture(MaterialParameterNames.Custom0, customTexture);

        MaterialInstance instance = registry.Resolve(new AssetHandle<AibouMaterial>(1), material);

        Assert.Equal(new Vector4(3f, 4f, 5f, 6f), instance.CustomData[0]);
        Assert.Equal(new Vector4(2.5f, 0f, 0f, 0f), instance.CustomData[1]);
        Assert.Equal(new Vector4(7f, 8f, 9f, 10f), instance.CustomData[2]);
        Assert.Equal(new Vector4(11f, 0f, 0f, 0f), instance.CustomData[3]);
        Assert.Equal(1.25f, instance.Params.ShadeColor.W);
        Assert.Equal(2.5f, instance.Params.RimColor.W);
        Assert.Equal(customTexture, instance.GetAssetTexture(MaterialTextureSlot.Custom0));

        var scalarOnly = new AibouMaterial { Name = "ScalarCustom0" };
        scalarOnly.SetScalar(MaterialParameterNames.Custom0, 12f);
        MaterialInstance scalarInstance = registry.Resolve(new AssetHandle<AibouMaterial>(2), scalarOnly);
        Assert.Equal(new Vector4(12f, 0f, 0f, 0f), scalarInstance.CustomData[0]);
    }

    [Fact]
    public void MaterialRegistry_GraphAliasesKeepTheirDeclaredCustomOffsets()
    {
        using var device = new MaterialShaderTests.CountingFakeRHIDevice();
        var library = new ShaderLibrary(device, new MaterialShaderTests.FakeShaderCompiler(),
            graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());
        var registry = new MaterialRegistry(library);

        var graphBuilder = new ShaderGraphBuilder("Game/CustomAliases");
        var padding = graphBuilder.Param("padding", 0.25f);
        var custom0 = graphBuilder.Param(MaterialParameterNames.Custom0, new Vector4(1f, 2f, 3f, 4f));
        var custom1 = graphBuilder.Param(MaterialParameterNames.Custom1, 0.5f);
        graphBuilder.Surface(albedo: custom0.Rgb, metallic: padding, roughness: custom1);
        ShaderGraphAsset graph = ShaderGraphAsset.Create(Guid.NewGuid().ToString("D"), graphBuilder.Build());
        MaterialTemplate template = registry.RegisterGraph(graph);

        Assert.True(template.TryGetParameterId(MaterialParameterNames.Custom0, out MaterialParamId custom0Id));
        Assert.Equal(MaterialParamKind.CustomVector, custom0Id.Kind);
        Assert.Equal(1, custom0Id.Index);
        Assert.True(template.TryGetParameterId(MaterialParameterNames.Custom1, out MaterialParamId custom1Id));
        Assert.Equal(MaterialParamKind.CustomScalar, custom1Id.Kind);
        Assert.Equal(1, custom1Id.Index);

        var material = new AibouMaterial { Name = "GraphVectorAlias", ShaderTemplate = graph.AssetId };
        material.SetScalar(MaterialParameterNames.Custom0, 9f);
        material.SetVector(MaterialParameterNames.Custom0, new Vector4(10f, 11f, 12f, 13f));
        material.SetScalar(MaterialParameterNames.Custom1, 14f);
        MaterialInstance instance = registry.Resolve(new AssetHandle<AibouMaterial>(3), material);

        Assert.Equal(new Vector4(0.25f, 14f, 0f, 0f), instance.CustomData[0]);
        Assert.Equal(new Vector4(10f, 11f, 12f, 13f), instance.CustomData[1]);
        Assert.Equal(Vector4.Zero, instance.CustomData[2]);
    }
}
