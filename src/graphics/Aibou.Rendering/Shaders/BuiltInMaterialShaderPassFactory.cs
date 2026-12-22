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
        ShaderFeatureFlags.MetalRoughTex;

    private static readonly (ShaderPassId Id, ShaderPassSource Source)[] Passes =
    [
        (ShaderPassId.ForwardMain, new ShaderPassSource
        {
            LogicalPath = "Passes/ForwardMain",
            VertexEntryPoint = "MainVS",
            PixelEntryPoint = "MainPS"
        }),
        (ShaderPassId.Transparent, new ShaderPassSource
        {
            LogicalPath = "Passes/Transparent",
            VertexEntryPoint = "MainVS",
            PixelEntryPoint = "TransparentPS"
        }),
        (ShaderPassId.ShadowCaster, new ShaderPassSource
        {
            LogicalPath = "Passes/ShadowCaster",
            VertexEntryPoint = "ShadowVS",
            PixelEntryPoint = "ShadowAlphaPS"
        }),
        (ShaderPassId.DepthPrePass, new ShaderPassSource
        {
            LogicalPath = "Passes/DepthPrePass",
            VertexEntryPoint = "DepthVS",
            PixelEntryPoint = "DepthPS"
        }),
        (ShaderPassId.RsmCaster, new ShaderPassSource
        {
            LogicalPath = "Passes/RsmCaster",
            VertexEntryPoint = "RsmVS",
            PixelEntryPoint = "RsmPS"
        }),
        (ShaderPassId.MeshletForward, new ShaderPassSource
        {
            LogicalPath = "Passes/MeshletForward",
            RequiredFeatures = Aibou.Shaders.ShaderFeature.MeshShaders,
            AmplificationEntryPoint = "MainAS",
            MeshEntryPoint = "MainMS",
            PixelEntryPoint = "MainPS"
        }),
        (ShaderPassId.Outline, new ShaderPassSource
        {
            LogicalPath = "Passes/Outline",
            VertexEntryPoint = "OutlineVS",
            PixelEntryPoint = "OutlinePS"
        })
    ];

    internal static void ApplyTo(ShaderAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        foreach ((ShaderPassId id, ShaderPassSource source) in Passes)
        {
            asset.SetPass(id, source);
        }
    }
}
