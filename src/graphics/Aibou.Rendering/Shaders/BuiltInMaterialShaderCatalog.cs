using Aibou.Rhi.Shaders.Graph;
using Aibou.Shaders.Generated;

namespace Aibou.Rendering.Shaders;

/// <summary>Built-in material shader assets and their engine source provider.</summary>
public sealed class BuiltInMaterialShaderCatalog
{
    private const ShaderFeatureFlags SupportedFeatures =
        ShaderFeatureFlags.Skinned |
        ShaderFeatureFlags.Morph |
        ShaderFeatureFlags.AlphaTest |
        ShaderFeatureFlags.DoubleSided |
        ShaderFeatureFlags.NormalMap |
        ShaderFeatureFlags.Emissive |
        ShaderFeatureFlags.MetalRoughTex;

    private static readonly (string Name, string Hlsl, string Wgsl)[] SurfacePaths =
    [
        ("Aibou/Standard", ShaderLibrary.GetGeneratedSurfacePath("Aibou/Standard", wgsl: false), ShaderLibrary.GetGeneratedSurfacePath("Aibou/Standard", wgsl: true)),
        ("Aibou/MToon", ShaderLibrary.GetGeneratedSurfacePath("Aibou/MToon", wgsl: false), ShaderLibrary.GetGeneratedSurfacePath("Aibou/MToon", wgsl: true)),
        ("Aibou/Unlit", ShaderLibrary.GetGeneratedSurfacePath("Aibou/Unlit", wgsl: false), ShaderLibrary.GetGeneratedSurfacePath("Aibou/Unlit", wgsl: true))
    ];

    /// <summary>Gets the standard, MToon, and unlit material shader assets.</summary>
    public IReadOnlyList<ShaderAsset> Shaders { get; }

    /// <summary>Gets built-in shader sources, including generated engine shaders and graph surfaces.</summary>
    public IShaderSourceProvider SourceProvider { get; }

    private BuiltInMaterialShaderCatalog(IShaderGraphEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(emitter);
        InMemoryShaderSourceProvider generatedSurfaces = new();
        foreach ((string name, string hlslPath, string wgslPath) in SurfacePaths)
        {
            ShaderGraph graph = name switch
            {
                ShaderLibrary.StandardTemplateName => BuiltInShaderGraphs.StandardPbr(),
                ShaderLibrary.MToonTemplateName => BuiltInShaderGraphs.MToon(),
                _ => BuiltInShaderGraphs.Unlit()
            };
            ShaderGraphCompilation compilation = ShaderGraphCompiler.Compile(graph, emitter);
            if (!string.IsNullOrEmpty(compilation.Hlsl))
            {
                generatedSurfaces.SetSource(hlslPath, compilation.Hlsl);
            }
            if (!string.IsNullOrEmpty(compilation.Wgsl))
            {
                generatedSurfaces.SetSource(wgslPath, compilation.Wgsl);
            }
        }

        SourceProvider = new CompositeShaderSourceProvider(
            generatedSurfaces,
            new GeneratedShaderSourceProvider(),
            new EmbeddedShaderSourceProvider());

        ShaderAsset[] shaders =
        [
            CreateShader(1, ShaderLibrary.StandardTemplateName, ShadingModelId.Pbr, SurfacePaths[0]),
            CreateShader(2, ShaderLibrary.MToonTemplateName, ShadingModelId.MToon, SurfacePaths[1]),
            CreateShader(3, ShaderLibrary.UnlitTemplateName, ShadingModelId.Unlit, SurfacePaths[2])
        ];
        Shaders = Array.AsReadOnly(shaders);
    }

    /// <summary>Creates the built-in material catalog for the supplied backend graph emitter.</summary>
    /// <param name="emitter">The target backend's shader graph emitter.</param>
    public static BuiltInMaterialShaderCatalog Create(IShaderGraphEmitter emitter) => new(emitter);

    private static ShaderAsset CreateShader(
        ushort id,
        string name,
        ShadingModelId shadingModel,
        (string Name, string Hlsl, string Wgsl) paths)
    {
        ShaderAsset asset = new(id, name, SupportedFeatures, shadingModel, paths.Hlsl, paths.Wgsl);
        asset.SetPass(ShaderPassId.ForwardMain, new ShaderPassSource { HlslPath = "Hlsl/Passes/ForwardMain.hlsl", WgslPath = "Wgsl/Passes/ForwardMain.wgsl", VertexEntryPoint = "MainVS", PixelEntryPoint = "MainPS" });
        asset.SetPass(ShaderPassId.Transparent, new ShaderPassSource { HlslPath = "Hlsl/Passes/Transparent.hlsl", WgslPath = "Wgsl/Passes/Transparent.wgsl", VertexEntryPoint = "MainVS", PixelEntryPoint = "TransparentPS" });
        asset.SetPass(ShaderPassId.ShadowCaster, new ShaderPassSource { HlslPath = "Hlsl/Passes/ShadowCaster.hlsl", WgslPath = "Wgsl/Passes/ShadowCaster.wgsl", VertexEntryPoint = "ShadowVS", PixelEntryPoint = "ShadowAlphaPS" });
        asset.SetPass(ShaderPassId.DepthPrePass, new ShaderPassSource { HlslPath = "Hlsl/Passes/DepthPrePass.hlsl", WgslPath = "Wgsl/Passes/DepthPrePass.wgsl", VertexEntryPoint = "DepthVS", PixelEntryPoint = "DepthPS" });
        asset.SetPass(ShaderPassId.RsmCaster, new ShaderPassSource { HlslPath = "Hlsl/Passes/RsmCaster.hlsl", WgslPath = "Wgsl/Passes/RsmCaster.wgsl", VertexEntryPoint = "RsmVS", PixelEntryPoint = "RsmPS" });
        asset.SetPass(ShaderPassId.MeshletForward, new ShaderPassSource { HlslPath = "Hlsl/Passes/MeshletForward.hlsl", WgslPath = string.Empty, AmplificationEntryPoint = "MainAS", MeshEntryPoint = "MainMS", PixelEntryPoint = "MainPS" });
        asset.SetPass(ShaderPassId.Outline, new ShaderPassSource { HlslPath = "Hlsl/Passes/Outline.hlsl", WgslPath = "Wgsl/Passes/Outline.wgsl", VertexEntryPoint = "OutlineVS", PixelEntryPoint = "OutlinePS" });
        return asset;
    }
}
