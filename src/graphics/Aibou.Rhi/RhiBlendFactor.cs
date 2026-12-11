namespace Aibou.Rhi;

/// <summary>
/// Specifies the source or destination blending factor used by <see cref="RhiBlendDesc"/>.
/// </summary>
public enum RhiBlendFactor : byte
{
    /// <summary>
    /// Blending factor of <c>(0, 0, 0, 0)</c>.
    /// </summary>
    Zero = 0,

    /// <summary>
    /// Blending factor of <c>(1, 1, 1, 1)</c>.
    /// </summary>
    One = 1,

    /// <summary>
    /// Blending factor of the source pixel RGB color.
    /// </summary>
    SrcColor = 2,

    /// <summary>
    /// Blending factor of <c>1 - SrcColor</c>.
    /// </summary>
    InvSrcColor = 3,

    /// <summary>
    /// Blending factor of the source pixel alpha replicated across channels.
    /// </summary>
    SrcAlpha = 4,

    /// <summary>
    /// Blending factor of <c>1 - SrcAlpha</c>.
    /// </summary>
    InvSrcAlpha = 5,

    /// <summary>
    /// Blending factor of the destination render-target RGB color.
    /// </summary>
    DstColor = 6,

    /// <summary>
    /// Blending factor of <c>1 - DstColor</c>.
    /// </summary>
    InvDstColor = 7,

    /// <summary>
    /// Blending factor of the destination render-target alpha replicated across channels.
    /// </summary>
    DstAlpha = 8,

    /// <summary>
    /// Blending factor of <c>1 - DstAlpha</c>.
    /// </summary>
    InvDstAlpha = 9,

    /// <summary>
    /// Blending factor of the constant color set via <see cref="IRhiCommandList.SetBlendConstant"/>.
    /// </summary>
    BlendFactor = 10,

    /// <summary>
    /// Blending factor of <c>1 - BlendFactor</c>, using the constant color set via <see cref="IRhiCommandList.SetBlendConstant"/>.
    /// </summary>
    InvBlendFactor = 11
}
