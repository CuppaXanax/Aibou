using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.Shaders.Graph;

namespace Aibou.Rendering;

/// <summary>The built-in shader requests and material passes required by renderer options for one capability tier.</summary>
public sealed class RendererShaderRequirements
{
    private readonly IReadOnlyList<RendererShaderPassRequirement> _materialPasses;
    private readonly IReadOnlyList<ShaderCompileRequest> _builtInRequests;

    /// <summary>Gets the tier used to derive these requirements.</summary>
    public RendererShaderTier Tier { get; }
    /// <summary>Gets the material pipelines selected by this renderer configuration.</summary>
    public IReadOnlyList<RendererShaderPassRequirement> MaterialPasses => _materialPasses;
    /// <summary>Gets the backend-independent built-in compiler requests.</summary>
    public IReadOnlyList<ShaderCompileRequest> BuiltInRequests => _builtInRequests;

    private RendererShaderRequirements(
        RendererShaderTier tier,
        IEnumerable<RendererShaderPassRequirement> materialPasses,
        IEnumerable<ShaderCompileRequest> builtInRequests)
    {
        Tier = tier;
        _materialPasses = Array.AsReadOnly(materialPasses.Distinct().ToArray());
        _builtInRequests = Array.AsReadOnly(builtInRequests
            .DistinctBy(static request => (request.Name, request.Stage, request.EntryPoint, request.Source))
            .OrderBy(static request => request.Name, StringComparer.Ordinal)
            .ThenBy(static request => request.Stage)
            .ToArray());
    }

    /// <summary>Derives renderer-owned material and built-in shader requirements without creating a graphics device.</summary>
    public static RendererShaderRequirements Create(
        RendererOptions options,
        RendererShaderTier tier,
        RhiShaderTarget target,
        IShaderSourceProvider? sourceOverrides = null,
        IShaderSourceProvider? sourceFallback = null,
        IShaderGraphEmitter? graphEmitter = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(tier.Name);

        RendererPassPlan plan = RendererPassPlan.Create(options, tier, compilerAvailable: true, target);

        IReadOnlyList<ShaderCompileRequest> requests = RendererBuiltInShaderRequests.ForRenderer(
            options,
            tier,
            target,
            sourceOverrides,
            sourceFallback,
            graphEmitter);
        return new RendererShaderRequirements(tier, plan.MaterialPasses, requests);
    }
}
