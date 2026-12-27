using Aibou.RHI;

namespace Aibou.Rendering.RenderGraph;

/// <summary>
/// Tracks a ping-pong pair of pooled GPU textures used for frame-to-frame history feedback in <see cref="RenderGraph"/>.
/// </summary>
internal struct HistoryTexturePair
{
    /// <summary>
    /// Gets or sets the first ping-pong texture slot.
    /// </summary>
    public PooledTexture Slot0;

    /// <summary>
    /// Gets or sets the second ping-pong texture slot.
    /// </summary>
    public PooledTexture Slot1;

    /// <summary>
    /// Gets or sets the descriptor shared by both history slots.
    /// </summary>
    public RHITextureDesc Desc;

    /// <summary>
    /// Gets or sets the active slot index for the current frame (<c>0</c> or <c>1</c>).
    /// </summary>
    public int CurrentSlot;

    /// <summary>
    /// Gets or sets the cached previous-frame resource node name.
    /// </summary>
    public string PreviousName;
}
