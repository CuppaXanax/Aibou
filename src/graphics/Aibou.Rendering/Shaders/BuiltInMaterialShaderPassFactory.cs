using Aibou.Rendering.Shaders.Passes;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;

namespace Aibou.Rendering.Shaders;

internal static class BuiltInMaterialShaderPassFactory
{
    internal const ShaderFeatureFlags SupportedFeatures =
        ShaderFeatureFlags.Skinned |
        ShaderFeatureFlags.Morph |
        ShaderFeatureFlags.AlphaTest |
        ShaderFeatureFlags.DoubleSided |
        ShaderFeatureFlags.NormalMap |
        ShaderFeatureFlags.Emissive |
        ShaderFeatureFlags.MetalRoughTex |
        ShaderFeatureFlags.StandardPbr |
        ShaderFeatureFlags.Deferred |
        ShaderFeatureFlags.SimplePoints |
        ShaderFeatureFlags.LitToon;

    private static readonly (ShaderPassId Id, ShaderPassSource Source, ShaderProgramReference Program)[] Definitions =
    [
        Define(ShaderPassId.ForwardMain, ForwardMainShader.Module, ForwardMainShader.Pass),
        Define(ShaderPassId.Transparent, TransparentShader.Module, TransparentShader.Pass),
        Define(ShaderPassId.ShadowCaster, ShadowCasterShader.Module, ShadowCasterShader.Pass),
        Define(ShaderPassId.DepthPrePass, DepthPrePassShader.Module, DepthPrePassShader.Pass),
        Define(ShaderPassId.RsmCaster, RsmCasterShader.Module, RsmCasterShader.Pass),
        Define(ShaderPassId.MeshletForward, MeshletForwardShader.Module, MeshletForwardShader.Pass),
        Define(ShaderPassId.Outline, OutlineShader.Module, OutlineShader.Pass)
    ];

    private static (ShaderPassId, ShaderPassSource, ShaderProgramReference) Define(
        ShaderPassId id, GeneratedShaderModule module, ShaderProgramReference program) =>
        (id, ShaderProgramContractResolver.CreatePassSource(module, program), program);

    internal static void ApplyTo(ShaderAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        foreach (var definition in Definitions)
        {
            asset.AssignPass(definition.Id, definition.Source, definition.Program);
        }
        asset.SetVisibilityRemapVertexFactory(supported: true);
    }
}
