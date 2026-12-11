namespace Aibou.Rhi;

/// <summary>
/// Describes the per-target color and alpha blending state for a graphics or mesh pipeline.
/// </summary>
public readonly record struct RhiBlendDesc
{
    /// <summary>
    /// Initializes a new <see cref="RhiBlendDesc"/> with opaque default state and all color channels writable.
    /// </summary>
    public RhiBlendDesc()
    {
        Enabled = false;
        SrcColor = RhiBlendFactor.One;
        DstColor = RhiBlendFactor.Zero;
        ColorOp = RhiBlendOp.Add;
        SrcAlpha = RhiBlendFactor.One;
        DstAlpha = RhiBlendFactor.Zero;
        AlphaOp = RhiBlendOp.Add;
        WriteMask = RhiColorWriteMask.All;
    }

    /// <summary>
    /// Gets a value indicating whether blending is enabled for the render target.
    /// </summary>
    public bool Enabled { get; init; }

    /// <summary>
    /// Gets the source color blend factor.
    /// </summary>
    public RhiBlendFactor SrcColor { get; init; }

    /// <summary>
    /// Gets the destination color blend factor.
    /// </summary>
    public RhiBlendFactor DstColor { get; init; }

    /// <summary>
    /// Gets the color blend operation.
    /// </summary>
    public RhiBlendOp ColorOp { get; init; }

    /// <summary>
    /// Gets the source alpha blend factor.
    /// </summary>
    public RhiBlendFactor SrcAlpha { get; init; }

    /// <summary>
    /// Gets the destination alpha blend factor.
    /// </summary>
    public RhiBlendFactor DstAlpha { get; init; }

    /// <summary>
    /// Gets the alpha blend operation.
    /// </summary>
    public RhiBlendOp AlphaOp { get; init; }

    /// <summary>
    /// Gets the RGBA channel write mask.
    /// </summary>
    public RhiColorWriteMask WriteMask { get; init; }

    /// <summary>
    /// Blending disabled; source pixels overwrite the destination directly.
    /// </summary>
    public static RhiBlendDesc Opaque => new();

    /// <summary>
    /// Standard non-premultiplied alpha blending: <c>Src * SrcAlpha + Dst * (1 - SrcAlpha)</c>.
    /// </summary>
    public static RhiBlendDesc AlphaBlend => new()
    {
        Enabled = true,
        SrcColor = RhiBlendFactor.SrcAlpha,
        DstColor = RhiBlendFactor.InvSrcAlpha,
        ColorOp = RhiBlendOp.Add,
        SrcAlpha = RhiBlendFactor.One,
        DstAlpha = RhiBlendFactor.InvSrcAlpha,
        AlphaOp = RhiBlendOp.Add,
        WriteMask = RhiColorWriteMask.All
    };

    /// <summary>
    /// Additive blending: <c>Src + Dst</c>.
    /// </summary>
    public static RhiBlendDesc Additive => new()
    {
        Enabled = true,
        SrcColor = RhiBlendFactor.One,
        DstColor = RhiBlendFactor.One,
        ColorOp = RhiBlendOp.Add,
        SrcAlpha = RhiBlendFactor.One,
        DstAlpha = RhiBlendFactor.One,
        AlphaOp = RhiBlendOp.Add,
        WriteMask = RhiColorWriteMask.All
    };

    /// <summary>
    /// Premultiplied alpha blending: <c>Src + Dst * (1 - SrcAlpha)</c>.
    /// </summary>
    public static RhiBlendDesc PremultipliedAlpha => new()
    {
        Enabled = true,
        SrcColor = RhiBlendFactor.One,
        DstColor = RhiBlendFactor.InvSrcAlpha,
        ColorOp = RhiBlendOp.Add,
        SrcAlpha = RhiBlendFactor.One,
        DstAlpha = RhiBlendFactor.InvSrcAlpha,
        AlphaOp = RhiBlendOp.Add,
        WriteMask = RhiColorWriteMask.All
    };

    /// <summary>
    /// Multiplicative blending: <c>Src * Dst</c>.
    /// </summary>
    public static RhiBlendDesc Multiply => new()
    {
        Enabled = true,
        SrcColor = RhiBlendFactor.DstColor,
        DstColor = RhiBlendFactor.Zero,
        ColorOp = RhiBlendOp.Add,
        SrcAlpha = RhiBlendFactor.DstAlpha,
        DstAlpha = RhiBlendFactor.Zero,
        AlphaOp = RhiBlendOp.Add,
        WriteMask = RhiColorWriteMask.All
    };

    /// <summary>
    /// Subtractive blending: <c>Src - Dst</c>.
    /// </summary>
    public static RhiBlendDesc Subtract => new()
    {
        Enabled = true,
        SrcColor = RhiBlendFactor.One,
        DstColor = RhiBlendFactor.One,
        ColorOp = RhiBlendOp.Subtract,
        SrcAlpha = RhiBlendFactor.One,
        DstAlpha = RhiBlendFactor.One,
        AlphaOp = RhiBlendOp.Subtract,
        WriteMask = RhiColorWriteMask.All
    };

    /// <summary>
    /// Reverse subtractive blending: <c>Dst - Src</c>.
    /// </summary>
    public static RhiBlendDesc RevSubtract => new()
    {
        Enabled = true,
        SrcColor = RhiBlendFactor.One,
        DstColor = RhiBlendFactor.One,
        ColorOp = RhiBlendOp.RevSubtract,
        SrcAlpha = RhiBlendFactor.One,
        DstAlpha = RhiBlendFactor.One,
        AlphaOp = RhiBlendOp.RevSubtract,
        WriteMask = RhiColorWriteMask.All
    };

    /// <summary>
    /// Constant-factor blending driven by <see cref="IRhiCommandList.SetBlendConstant"/>: <c>Src * Factor + Dst * (1 - Factor)</c>.
    /// </summary>
    public static RhiBlendDesc ConstantAlpha => new()
    {
        Enabled = true,
        SrcColor = RhiBlendFactor.BlendFactor,
        DstColor = RhiBlendFactor.InvBlendFactor,
        ColorOp = RhiBlendOp.Add,
        SrcAlpha = RhiBlendFactor.BlendFactor,
        DstAlpha = RhiBlendFactor.InvBlendFactor,
        AlphaOp = RhiBlendOp.Add,
        WriteMask = RhiColorWriteMask.All
    };

    /// <summary>
    /// Converts a legacy <see cref="RhiBlendMode"/> preset into an explicit <see cref="RhiBlendDesc"/>.
    /// </summary>
    /// <param name="mode">The blend mode preset.</param>
    /// <param name="colorWriteEnabled">Whether RGBA color channel writes are enabled.</param>
    /// <returns>The corresponding <see cref="RhiBlendDesc"/>.</returns>
    public static RhiBlendDesc FromMode(RhiBlendMode mode, bool colorWriteEnabled = true)
    {
        RhiBlendDesc desc = mode switch
        {
            RhiBlendMode.AlphaBlend => AlphaBlend,
            RhiBlendMode.Additive => Additive,
            RhiBlendMode.PremultipliedAlpha => PremultipliedAlpha,
            _ => Opaque
        };

        return colorWriteEnabled ? desc : desc with { WriteMask = RhiColorWriteMask.None };
    }
}
