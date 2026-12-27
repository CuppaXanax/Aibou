using Aibou.Rendering.RenderGraph;
using Aibou.RHI;

namespace Aibou.Rendering.PostProcess;

/// <summary>
/// Provides a vendor or platform-specific temporal reconstruction pass in place of the built-in TAA resolve.
/// </summary>
/// <remarks>
/// The pass must preserve HDR color and expose its resolved output as the <c>TaaHistory</c> render-graph texture.
/// Implementations own their history invalidation on camera cuts and output-size changes.
/// </remarks>
public interface IPostProcessReconstructionExtension
{
    /// <summary>Returns whether this extension supports the active device.</summary>
    bool IsSupported(IRHIDevice device);

    /// <summary>Creates the reconstruction pass for the active renderer options.</summary>
    IRenderPass CreatePass(RendererOptions options);
}
