namespace Aibou.RHI;

/// <summary>
/// Describes the per-target color and alpha blending state for a graphics or mesh pipeline.
/// </summary>
public readonly record struct RHIBlendDesc
{
    /// <summary>
    /// Initializes a new <see cref="RHIBlendDesc"/> with opaque default state and all color channels writable.
    /// </summary>
    public RHIBlendDesc()
    {
        Enabled = false;
        SrcColor = RHIBlendFactor.One;
        DstColor = RHIBlendFactor.Zero;
        ColorOp = RHIBlendOp.Add;
        SrcAlpha = RHIBlendFactor.One;
        DstAlpha = RHIBlendFactor.Zero;
        AlphaOp = RHIBlendOp.Add;
        WriteMask = RHIColorWriteMask.All;
    }

    /// <summary>
    /// Gets a value indicating whether blending is enabled for the render target.
    /// </summary>
    public bool Enabled { get; init; }

    /// <summary>
    /// Gets the source color blend factor.
    /// </summary>
    public RHIBlendFactor SrcColor { get; init; }

    /// <summary>
    /// Gets the destination color blend factor.
    /// </summary>
    public RHIBlendFactor DstColor { get; init; }

    /// <summary>
    /// Gets the color blend operation.
    /// </summary>
    public RHIBlendOp ColorOp { get; init; }

    /// <summary>
    /// Gets the source alpha blend factor.
    /// </summary>
    public RHIBlendFactor SrcAlpha { get; init; }

    /// <summary>
    /// Gets the destination alpha blend factor.
    /// </summary>
    public RHIBlendFactor DstAlpha { get; init; }

    /// <summary>
    /// Gets the alpha blend operation.
    /// </summary>
    public RHIBlendOp AlphaOp { get; init; }

    /// <summary>
    /// Gets the RGBA channel write mask.
    /// </summary>
    public RHIColorWriteMask WriteMask { get; init; }

    /// <summary>
    /// Blending disabled; source pixels overwrite the destination directly.
    /// </summary>
    public static RHIBlendDesc Opaque => new();

    /// <summary>
    /// Standard non-premultiplied alpha blending: <c>Src * SrcAlpha + Dst * (1 - SrcAlpha)</c>.
    /// </summary>
    public static RHIBlendDesc AlphaBlend => new()
    {
        Enabled = true,
        SrcColor = RHIBlendFactor.SrcAlpha,
        DstColor = RHIBlendFactor.InvSrcAlpha,
        ColorOp = RHIBlendOp.Add,
        SrcAlpha = RHIBlendFactor.One,
        DstAlpha = RHIBlendFactor.InvSrcAlpha,
        AlphaOp = RHIBlendOp.Add,
        WriteMask = RHIColorWriteMask.All
    };

    /// <summary>
    /// Additive blending: <c>Src + Dst</c>.
    /// </summary>
    public static RHIBlendDesc Additive => new()
    {
        Enabled = true,
        SrcColor = RHIBlendFactor.One,
        DstColor = RHIBlendFactor.One,
        ColorOp = RHIBlendOp.Add,
        SrcAlpha = RHIBlendFactor.One,
        DstAlpha = RHIBlendFactor.One,
        AlphaOp = RHIBlendOp.Add,
        WriteMask = RHIColorWriteMask.All
    };

    /// <summary>
    /// Premultiplied alpha blending: <c>Src + Dst * (1 - SrcAlpha)</c>.
    /// </summary>
    public static RHIBlendDesc PremultipliedAlpha => new()
    {
        Enabled = true,
        SrcColor = RHIBlendFactor.One,
        DstColor = RHIBlendFactor.InvSrcAlpha,
        ColorOp = RHIBlendOp.Add,
        SrcAlpha = RHIBlendFactor.One,
        DstAlpha = RHIBlendFactor.InvSrcAlpha,
        AlphaOp = RHIBlendOp.Add,
        WriteMask = RHIColorWriteMask.All
    };

    /// <summary>
    /// Multiplicative blending: <c>Src * Dst</c>.
    /// </summary>
    public static RHIBlendDesc Multiply => new()
    {
        Enabled = true,
        SrcColor = RHIBlendFactor.DstColor,
        DstColor = RHIBlendFactor.Zero,
        ColorOp = RHIBlendOp.Add,
        SrcAlpha = RHIBlendFactor.DstAlpha,
        DstAlpha = RHIBlendFactor.Zero,
        AlphaOp = RHIBlendOp.Add,
        WriteMask = RHIColorWriteMask.All
    };

    /// <summary>
    /// Subtractive blending: <c>Src - Dst</c>.
    /// </summary>
    public static RHIBlendDesc Subtract => new()
    {
        Enabled = true,
        SrcColor = RHIBlendFactor.One,
        DstColor = RHIBlendFactor.One,
        ColorOp = RHIBlendOp.Subtract,
        SrcAlpha = RHIBlendFactor.One,
        DstAlpha = RHIBlendFactor.One,
        AlphaOp = RHIBlendOp.Subtract,
        WriteMask = RHIColorWriteMask.All
    };

    /// <summary>
    /// Reverse subtractive blending: <c>Dst - Src</c>.
    /// </summary>
    public static RHIBlendDesc RevSubtract => new()
    {
        Enabled = true,
        SrcColor = RHIBlendFactor.One,
        DstColor = RHIBlendFactor.One,
        ColorOp = RHIBlendOp.RevSubtract,
        SrcAlpha = RHIBlendFactor.One,
        DstAlpha = RHIBlendFactor.One,
        AlphaOp = RHIBlendOp.RevSubtract,
        WriteMask = RHIColorWriteMask.All
    };

    /// <summary>
    /// Constant-factor blending driven by <see cref="IRHICommandList.SetBlendConstant"/>: <c>Src * Factor + Dst * (1 - Factor)</c>.
    /// </summary>
    public static RHIBlendDesc ConstantAlpha => new()
    {
        Enabled = true,
        SrcColor = RHIBlendFactor.BlendFactor,
        DstColor = RHIBlendFactor.InvBlendFactor,
        ColorOp = RHIBlendOp.Add,
        SrcAlpha = RHIBlendFactor.BlendFactor,
        DstAlpha = RHIBlendFactor.InvBlendFactor,
        AlphaOp = RHIBlendOp.Add,
        WriteMask = RHIColorWriteMask.All
    };

    /// <summary>
    /// Converts a legacy <see cref="RHIBlendMode"/> preset into an explicit <see cref="RHIBlendDesc"/>.
    /// </summary>
    /// <param name="mode">The blend mode preset.</param>
    /// <param name="colorWriteEnabled">Whether RGBA color channel writes are enabled.</param>
    /// <returns>The corresponding <see cref="RHIBlendDesc"/>.</returns>
    public static RHIBlendDesc FromMode(RHIBlendMode mode, bool colorWriteEnabled = true)
    {
        RHIBlendDesc desc = mode switch
        {
            RHIBlendMode.AlphaBlend => AlphaBlend,
            RHIBlendMode.Additive => Additive,
            RHIBlendMode.PremultipliedAlpha => PremultipliedAlpha,
            _ => Opaque
        };

        return colorWriteEnabled ? desc : desc with { WriteMask = RHIColorWriteMask.None };
    }
}
