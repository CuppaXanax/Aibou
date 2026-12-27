using Aibou.RHI;

namespace Aibou.Rendering.RenderGraph;

/// <summary>
/// Tracks a pooled transient GPU texture handle alongside its most recent resource state across frames.
/// </summary>
internal struct PooledTexture
{
    /// <summary>
    /// Gets or sets the pooled GPU texture handle.
    /// </summary>
    public RHITextureHandle Handle;

    /// <summary>
    /// Gets or sets the resource state at the end of the previous frame.
    /// </summary>
    public RHIResourceState LastState;

    /// <summary>
    /// Gets or sets the descriptor used to create the pooled texture.
    /// </summary>
    public RHITextureDesc Desc;
}
