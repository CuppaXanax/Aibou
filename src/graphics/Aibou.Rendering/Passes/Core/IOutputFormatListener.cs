using Aibou.RHI;

namespace Aibou.Rendering.Passes;

/// <summary>Receives notifications when the renderer output format changes.</summary>
public interface IOutputFormatListener
{
    /// <summary>Invalidates pipelines that depend on the previous output format.</summary>
    void InvalidateOutputPipelines(RHIFormat previousFormat);
}
