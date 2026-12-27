using System.Collections.ObjectModel;
using Aibou.RHI.Shaders.Graph;
using Aibou.Shaders;
using Aibou.Shaders.Generated;
using Aibou.Shaders.Contracts;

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

    private readonly List<ShaderAsset> _shaders = [];
    private readonly ReadOnlyCollection<ShaderAsset> _shaderView;
    private readonly InMemoryShaderSourceProvider _generatedSurfaces = new();
    private readonly IShaderGraphEmitter _emitter;
    private readonly Dictionary<ShaderSurfaceReference, ShaderAsset> _surfaces = new();
    private readonly Dictionary<string, ShaderAsset> _graphs = new(StringComparer.Ordinal);
    private ushort _nextShaderId = 4;

    /// <summary>Gets built-in and registered custom material shader assets.</summary>
    public IReadOnlyList<ShaderAsset> Shaders => _shaderView;

    /// <summary>Gets built-in shader sources, including generated engine shaders and graph surfaces.</summary>
    public IShaderSourceProvider SourceProvider { get; }

    private BuiltInMaterialShaderCatalog(IShaderGraphEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(emitter);
        _emitter = emitter;
        var compilations = new Dictionary<string, ShaderGraphCompilation>(StringComparer.Ordinal);
        foreach ((string name, string surfacePath) in SurfacePaths)
        {
            ShaderGraph graph = name switch
            {
                ShaderLibrary.StandardTemplateName => BuiltInShaderGraphs.StandardPbr(),
                ShaderLibrary.MToonTemplateName => BuiltInShaderGraphs.MToon(),
                _ => BuiltInShaderGraphs.Unlit()
            };
            ShaderGraphCompilation compilation = ShaderGraphCompiler.Compile(graph, emitter);
            compilations.Add(name, compilation);
            string hlslPath = ShaderLibrary.ResolveSurfacePath(surfacePath, wgsl: false);
            string wgslPath = ShaderLibrary.ResolveSurfacePath(surfacePath, wgsl: true);
            if (!string.IsNullOrEmpty(compilation.Hlsl))
            {
                _generatedSurfaces.SetSource(hlslPath, compilation.Hlsl);
            }
            if (!string.IsNullOrEmpty(compilation.Wgsl))
            {
                _generatedSurfaces.SetSource(wgslPath, compilation.Wgsl);
            }
        }

        SourceProvider = new CompositeShaderSourceProvider(
            _generatedSurfaces,
            new GeneratedShaderSourceProvider(),
            new EmbeddedShaderSourceProvider());

        _shaders.AddRange(
        [
            CreateShader(1, ShaderLibrary.StandardTemplateName, ShadingModelId.Pbr, SurfacePaths[0], compilations[ShaderLibrary.StandardTemplateName]),
            CreateShader(2, ShaderLibrary.MToonTemplateName, ShadingModelId.MToon, SurfacePaths[1], compilations[ShaderLibrary.MToonTemplateName]),
            CreateShader(3, ShaderLibrary.UnlitTemplateName, ShadingModelId.Unlit, SurfacePaths[2], compilations[ShaderLibrary.UnlitTemplateName])
        ]);
        _shaderView = _shaders.AsReadOnly();
    }

    /// <summary>Creates the built-in material catalog for the supplied backend graph emitter.</summary>
    /// <param name="emitter">The target backend's shader graph emitter.</param>
    public static BuiltInMaterialShaderCatalog Create(IShaderGraphEmitter emitter) => new(emitter);

    /// <summary>Registers a generated material surface by stable contract and surface identity.</summary>
    public ShaderAsset RegisterSurface(ShaderSurfaceReference surface, GeneratedShaderModule module)
    {
        if (_surfaces.TryGetValue(surface, out ShaderAsset? existing))
        {
            ShaderSurfaceComposition existingComposition = ShaderSurfaceComposition.Resolve(surface, module, _shaders, _emitter);
            existingComposition.ValidateGeneratedSources(module, SourceProvider);
            return existing;
        }

        ShaderSurfaceComposition composition = ShaderSurfaceComposition.Resolve(surface, module, _shaders, _emitter);
        if (_shaders.Any(shader => string.Equals(shader.Name, composition.Name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"Shader surface template '{composition.Name}' is already registered.");
        }

        composition.ValidateGeneratedSources(module, SourceProvider);
        ShaderAsset asset = new(
            NextShaderId(),
            composition.Name,
            composition.Family.SupportedFeatures,
            composition.Family.DefaultShadingModel,
            composition.SurfacePath);
        BuiltInMaterialShaderPassFactory.ApplyTo(asset);
        composition.ApplyTo(asset, module);
        composition.RegisterGeneratedSources(module, _generatedSurfaces, SourceProvider);

        _shaders.Add(asset);
        _surfaces.Add(surface, asset);
        return asset;
    }

    /// <summary>Registers a bounded graph asset and its target compilation in this material catalog.</summary>
    public ShaderAsset RegisterGraph(ShaderGraphAsset graph, ShaderGraphCompilation compilation)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(compilation);
        if (_graphs.TryGetValue(graph.AssetId, out ShaderAsset? registered))
        {
            if (registered.Graph?.ContentHash != graph.Graph.ContentHash)
            {
                throw new InvalidOperationException(
                    $"Shader graph asset ID '{graph.AssetId}' is already registered with different graph content.");
            }

            return registered;
        }

        ShaderAsset? sameName = _shaders.FirstOrDefault(shader =>
            string.Equals(shader.Name, graph.Graph.Name, StringComparison.OrdinalIgnoreCase));
        if (sameName is not null)
        {
            if (sameName.Graph?.ContentHash != graph.Graph.ContentHash ||
                (sameName.GraphAsset is not null &&
                 !string.Equals(sameName.GraphAsset.AssetId, graph.AssetId, StringComparison.Ordinal)))
            {
                throw new InvalidOperationException($"A different shader named '{graph.Graph.Name}' is already registered.");
            }

            sameName.GraphCompilation = compilation;
            sameName.GraphAsset = graph;
            _graphs.Add(graph.AssetId, sameName);
            SetGraphSource(graph.Graph.Name, compilation);
            return sameName;
        }

        string surfacePath = ShaderLibrary.GetGeneratedSurfacePath(graph.Graph.Name);
        SetGraphSource(graph.Graph.Name, compilation);
        ShadingModelId shadingModel = graph.Graph.HasCustomLighting ? ShadingModelId.Custom : ShadingModelId.Pbr;
        ShaderAsset asset = new(
            NextShaderId(),
            graph.Graph.Name,
            BuiltInMaterialShaderPassFactory.SupportedFeatures,
            shadingModel,
            surfacePath)
        {
            GraphCompilation = compilation,
            GraphAsset = graph
        };
        BuiltInMaterialShaderPassFactory.ApplyTo(asset);
        _shaders.Add(asset);
        _graphs.Add(graph.AssetId, asset);
        return asset;
    }

    /// <summary>Looks up a generated surface by stable identity.</summary>
    public bool TryResolveSurface(ShaderSurfaceReference surface, out ShaderAsset? shader) =>
        _surfaces.TryGetValue(surface, out shader);

    /// <summary>Looks up a graph shader by stable graph asset ID.</summary>
    public bool TryResolveGraph(string assetId, out ShaderAsset? shader) =>
        _graphs.TryGetValue(assetId, out shader);

    private static ShaderAsset CreateShader(
        ushort id,
        string name,
        ShadingModelId shadingModel,
        (string Name, string SurfacePath) paths,
        ShaderGraphCompilation compilation)
    {
        ShaderAsset asset = new(id, name, BuiltInMaterialShaderPassFactory.SupportedFeatures, shadingModel, paths.SurfacePath);
        asset.GraphCompilation = compilation;
        BuiltInMaterialShaderPassFactory.ApplyTo(asset);
        return asset;
    }

    private void SetGraphSource(string name, ShaderGraphCompilation compilation)
    {
        string surfacePath = ShaderLibrary.GetGeneratedSurfacePath(name);
        string hlslPath = ShaderLibrary.ResolveSurfacePath(surfacePath, wgsl: false);
        string wgslPath = ShaderLibrary.ResolveSurfacePath(surfacePath, wgsl: true);
        if (!string.IsNullOrEmpty(compilation.Hlsl))
        {
            _generatedSurfaces.SetSource(hlslPath, compilation.Hlsl);
        }
        if (!string.IsNullOrEmpty(compilation.Wgsl))
        {
            _generatedSurfaces.SetSource(wgslPath, compilation.Wgsl);
        }
    }

    private ushort NextShaderId()
    {
        if (_nextShaderId == 0)
        {
            throw new InvalidOperationException("Shader material catalog exhausted its runtime shader ID range.");
        }

        return _nextShaderId++;
    }

}
