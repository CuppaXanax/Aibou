using Aibou.Rhi.Shaders.Graph;
using Aibou.Shaders.Generated;

namespace Aibou.Rendering.Shaders;

/// <summary>Built-in material shader assets and their engine source provider.</summary>
public sealed class BuiltInMaterialShaderCatalog
{
    private static readonly (string Name, string SurfacePath)[] SurfacePaths =
    [
        ("Aibou/Standard", ShaderLibrary.GetGeneratedSurfacePath("Aibou/Standard")),
        ("Aibou/MToon", ShaderLibrary.GetGeneratedSurfacePath("Aibou/MToon")),
        ("Aibou/Unlit", ShaderLibrary.GetGeneratedSurfacePath("Aibou/Unlit"))
    ];

    /// <summary>Gets the standard, MToon, and unlit material shader assets.</summary>
    public IReadOnlyList<ShaderAsset> Shaders { get; }

    /// <summary>Gets built-in shader sources, including generated engine shaders and graph surfaces.</summary>
    public IShaderSourceProvider SourceProvider { get; }

    private BuiltInMaterialShaderCatalog(IShaderGraphEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(emitter);
        InMemoryShaderSourceProvider generatedSurfaces = new();
        foreach ((string name, string surfacePath) in SurfacePaths)
        {
            ShaderGraph graph = name switch
            {
                ShaderLibrary.StandardTemplateName => BuiltInShaderGraphs.StandardPbr(),
                ShaderLibrary.MToonTemplateName => BuiltInShaderGraphs.MToon(),
                _ => BuiltInShaderGraphs.Unlit()
            };
            ShaderGraphCompilation compilation = ShaderGraphCompiler.Compile(graph, emitter);
            string hlslPath = ShaderLibrary.ResolveSurfacePath(surfacePath, wgsl: false);
            string wgslPath = ShaderLibrary.ResolveSurfacePath(surfacePath, wgsl: true);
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
        (string Name, string SurfacePath) paths)
    {
        ShaderAsset asset = new(id, name, BuiltInMaterialShaderPassFactory.SupportedFeatures, shadingModel, paths.SurfacePath);
        BuiltInMaterialShaderPassFactory.ApplyTo(asset);
        return asset;
    }
}
