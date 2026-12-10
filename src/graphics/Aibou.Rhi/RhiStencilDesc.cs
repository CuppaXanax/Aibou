namespace Aibou.Rhi;

/// <summary>
/// Describes stencil test and write state for a graphics pipeline.
/// </summary>
public readonly record struct RhiStencilDesc
{
    public bool Enabled { get; init; }
    public byte ReadMask { get; init; }
    public byte WriteMask { get; init; }
    public RhiCompareFunc Compare { get; init; }
    public RhiStencilOp PassOp { get; init; }
    public RhiStencilOp FailOp { get; init; }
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
