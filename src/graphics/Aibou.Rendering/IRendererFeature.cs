using Aibou.Rendering.RenderGraph;
using Aibou.RHI;
using Aibou.RHI.Shaders.Graph;

namespace Aibou.Rendering;

/// <summary>Provides optional render passes, frame preparation, and shader requirements to a renderer.</summary>
public interface IRendererFeature : IDisposable
{
    /// <summary>Gets the stable feature name used for diagnostics.</summary>
    string Name { get; }

    /// <summary>Contributes render passes and initializes feature-owned GPU resources.</summary>
    void ConfigurePasses(RendererFeaturePassContext context);

    /// <summary>Prepares feature-owned frame data before rendering.</summary>
    void OnBeforeFrame(RendererSubsystem renderer, RenderScene scene, ulong frameIndex);

    /// <summary>Contributes shader requests for runtime compilation and offline shader cooking.</summary>
    void CollectShaderRequests(RHIShaderTarget target, IList<ShaderCompileRequest> requests);
}
