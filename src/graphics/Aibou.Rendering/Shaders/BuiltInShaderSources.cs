using Aibou.RHI;
using Aibou.RHI.Shaders.Graph;
using Aibou.Shaders.Generated;

namespace Aibou.Rendering.Shaders;

/// <summary>Host-local flattened sources for graph-backed built-in passes.</summary>
public sealed class BuiltInShaderSources
{
    private readonly Lazy<string> _mainScene;
    private readonly Lazy<string> _shadowCaster;
    private readonly Lazy<string> _rsmCaster;

    /// <summary>Creates sources using the supplied host's graph emitter.</summary>
    public BuiltInShaderSources(IShaderGraphEmitter emitter)
        : this(emitter, null, null)
    {
    }

    internal BuiltInShaderSources(IShaderGraphEmitter emitter, IShaderSourceProvider? overrides, IShaderSourceProvider? fallback)
    {
        ArgumentNullException.ThrowIfNull(emitter);
        var target = emitter.Language switch
        {
            ShaderTargetLanguage.Hlsl => RHIShaderTarget.Hlsl6_6,
            ShaderTargetLanguage.Wgsl => RHIShaderTarget.Wgsl,
            _ => throw new NotSupportedException($"Unsupported graph emitter: {emitter.Language}.")
        };
        var surface = new Lazy<ShaderGraphCompilation>(() => ShaderGraphCompiler.Compile(BuiltInShaderGraphs.StandardPbr(), emitter));
        Lazy<string> Pass(string logicalPath) => new(() => FlattenStandardPass(
            ShaderSourcePathResolver.Resolve(logicalPath, target), target.IsWgsl, surface.Value, overrides, fallback));
        _mainScene = Pass("Passes/ForwardMain");
        _shadowCaster = Pass("Passes/ShadowCaster");
        _rsmCaster = Pass("Passes/RsmCaster");
    }

    /// <summary>Gets the flattened main scene source for the host's emitter.</summary>
    public string MainScene => _mainScene.Value;
    /// <summary>Gets the flattened shadow caster source for the host's emitter.</summary>
    public string ShadowCaster => _shadowCaster.Value;
    /// <summary>Gets the flattened reflective shadow map source for the host's emitter.</summary>
    public string RsmCaster => _rsmCaster.Value;

    private static string FlattenStandardPass(string passPath, bool wgsl, ShaderGraphCompilation compilation,
        IShaderSourceProvider? overrides, IShaderSourceProvider? fallback)
    {
        var surfaces = new InMemoryShaderSourceProvider();
        string surfacePath = ShaderLibrary.GetGeneratedSurfacePath(ShaderLibrary.StandardTemplateName, wgsl);
        surfaces.SetSource(surfacePath, wgsl ? compilation.Wgsl : compilation.Hlsl);
        var provider = new CompositeShaderSourceProvider(surfaces, new GeneratedShaderSourceProvider());
        if (fallback != null)
        {
            provider.Prepend(fallback);
        }
        if (overrides != null)
        {
            provider.Prepend(overrides);
        }
        var preprocessor = new ShaderPreprocessor(provider);
        var virtualIncludes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["AibouSurface"] = surfacePath,
            ["AibouSurfaceModule"] = string.Empty
        };
        IReadOnlySet<string>? defines = wgsl ? new HashSet<string>(StringComparer.Ordinal) { "AIBOU_WEBGPU" } : null;
        return preprocessor.Preprocess(passPath, defines, virtualIncludes, emitLineDirectives: !wgsl);
    }
}
