namespace Aibou.RHI;

/// <summary>
/// Describes stencil test and write state for a graphics pipeline.
/// </summary>
public readonly record struct RHIStencilDesc
{
    /// <summary>Gets or sets whether stencil testing and stencil writes are enabled.</summary>
    public bool Enabled { get; init; }
    /// <summary>Gets or sets the read mask.</summary>
    public byte ReadMask { get; init; }
    /// <summary>Gets or sets the write mask.</summary>
    public byte WriteMask { get; init; }
    /// <summary>Gets or sets the compare.</summary>
    public RHICompareFunc Compare { get; init; }
    /// <summary>Gets or sets the pass op.</summary>
    public RHIStencilOp PassOp { get; init; }
    /// <summary>Gets or sets the fail op.</summary>
    public RHIStencilOp FailOp { get; init; }
    /// <summary>Gets or sets the depth fail op.</summary>
    public RHIStencilOp DepthFailOp { get; init; }

    /// <summary>
    /// Gets a disabled stencil configuration with full read and write masks.
    /// </summary>
    public static RHIStencilDesc Disabled => new()
    {
        Enabled = false,
        ReadMask = 0xFF,
        WriteMask = 0xFF,
        Compare = RHICompareFunc.Always,
        PassOp = RHIStencilOp.Keep,
        FailOp = RHIStencilOp.Keep,
        DepthFailOp = RHIStencilOp.Keep
    };
}
