using Aibou.Rhi.Shaders.Graph;
using Aibou.Shaders.Generated;

namespace Aibou.Rendering.Shaders;

/// <summary>Host-local flattened sources for graph-backed built-in passes.</summary>
public sealed class BuiltInShaderSources
{
    private readonly IShaderGraphEmitter _emitter;
    private readonly Lazy<string> _mainSceneHlsl;
    private readonly Lazy<string> _mainSceneWgsl;
    private readonly Lazy<string> _shadowCasterWgsl;
    private readonly Lazy<string> _rsmCasterWgsl;

    /// <summary>Creates sources using the supplied host's graph emitter.</summary>
    public BuiltInShaderSources(IShaderGraphEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(emitter);
        _emitter = emitter;
        _mainSceneHlsl = new(() => FlattenStandardPass("Hlsl/Passes/ForwardMain.hlsl", wgsl: false));
        _mainSceneWgsl = new(() => FlattenStandardPass("Wgsl/Passes/ForwardMain.wgsl", wgsl: true));
        _shadowCasterWgsl = new(() => FlattenStandardPass("Wgsl/Passes/ShadowCaster.wgsl", wgsl: true));
        _rsmCasterWgsl = new(() => FlattenStandardPass("Wgsl/Passes/RsmCaster.wgsl", wgsl: true));
    }

    /// <summary>Gets the flattened HLSL main scene source.</summary>
    public string MainSceneHlsl => _mainSceneHlsl.Value;
    /// <summary>Gets the flattened WGSL main scene source.</summary>
    public string MainSceneWgsl => _mainSceneWgsl.Value;
    /// <summary>Gets the flattened WGSL shadow caster source.</summary>
    public string ShadowCasterWgsl => _shadowCasterWgsl.Value;
    /// <summary>Gets the flattened WGSL reflective shadow map source.</summary>
    public string RsmCasterWgsl => _rsmCasterWgsl.Value;

    private string FlattenStandardPass(string passPath, bool wgsl)
    {
        var surfaces = new InMemoryShaderSourceProvider();
        string surfacePath = ShaderLibrary.GetGeneratedSurfacePath(ShaderLibrary.StandardTemplateName, wgsl);
        if ((wgsl && _emitter.Language != ShaderTargetLanguage.Wgsl) ||
            (!wgsl && _emitter.Language != ShaderTargetLanguage.Hlsl))
        {
            throw new InvalidOperationException($"The {_emitter.Language} graph emitter cannot generate {(wgsl ? "WGSL" : "HLSL")} sources.");
        }

        ShaderGraphCompilation compilation = ShaderGraphCompiler.Compile(BuiltInShaderGraphs.StandardPbr(), _emitter);
        surfaces.SetSource(surfacePath, wgsl ? compilation.Wgsl : compilation.Hlsl);
        var provider = new CompositeShaderSourceProvider(surfaces, new GeneratedShaderSourceProvider());
        var preprocessor = new ShaderPreprocessor(provider);
        var virtualIncludes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["AibouSurface"] = surfacePath
        };
        IReadOnlySet<string>? defines = wgsl ? new HashSet<string>(StringComparer.Ordinal) { "AIBOU_WEBGPU" } : null;
        return preprocessor.Preprocess(passPath, defines, virtualIncludes, emitLineDirectives: !wgsl);
    }
}
