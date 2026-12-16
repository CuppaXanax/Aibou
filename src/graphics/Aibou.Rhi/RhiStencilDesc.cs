namespace Aibou.Rhi;

/// <summary>
/// Describes stencil test and write state for a graphics pipeline.
/// </summary>
public readonly record struct RhiStencilDesc
{
    /// <summary>Gets or sets whether stencil testing and stencil writes are enabled.</summary>
    public bool Enabled { get; init; }
    /// <summary>Gets or sets the read mask.</summary>
    public byte ReadMask { get; init; }
    /// <summary>Gets or sets the write mask.</summary>
    public byte WriteMask { get; init; }
    /// <summary>Gets or sets the compare.</summary>
    public RhiCompareFunc Compare { get; init; }
    /// <summary>Gets or sets the pass op.</summary>
    public RhiStencilOp PassOp { get; init; }
    /// <summary>Gets or sets the fail op.</summary>
    public RhiStencilOp FailOp { get; init; }
    /// <summary>Gets or sets the depth fail op.</summary>
    public RhiStencilOp DepthFailOp { get; init; }

    /// <summary>
    /// Gets a disabled stencil configuration with full read and write masks.
    /// </summary>
    public static RhiStencilDesc Disabled => new()
    {
        Enabled = false,
        ReadMask = 0xFF,
        WriteMask = 0xFF,
        Compare = RhiCompareFunc.Always,
        PassOp = RhiStencilOp.Keep,
        FailOp = RhiStencilOp.Keep,
        DepthFailOp = RhiStencilOp.Keep
    };
}
