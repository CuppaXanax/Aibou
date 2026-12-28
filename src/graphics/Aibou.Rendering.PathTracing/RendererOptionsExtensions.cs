using Aibou.Rendering.RenderGraph;

namespace Aibou.Rendering;

/// <summary>Provides path-tracing feature configuration for renderer options.</summary>
public static class RendererOptionsExtensions
{
    /// <summary>Registers the built-in path-tracing renderer feature.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "Feature ownership transfers to the supplied renderer options.")]
    public static RendererOptions AddPathTracing(this RendererOptions options, params IRenderPass[] passes)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(passes);
        return options.AddFeature(new PathTracingRendererFeature(options, passes));
    }
}
