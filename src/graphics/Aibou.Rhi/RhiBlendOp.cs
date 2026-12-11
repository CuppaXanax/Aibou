namespace Aibou.Rhi;

/// <summary>
/// Specifies the arithmetic operation combining source and destination blend terms in <see cref="RhiBlendDesc"/>.
/// </summary>
public enum RhiBlendOp : byte
{
    /// <summary>
    /// Adds source and destination terms: <c>Src * SrcFactor + Dst * DstFactor</c>.
    /// </summary>
    Add = 0,

    /// <summary>
    /// Subtracts destination from source: <c>Src * SrcFactor - Dst * DstFactor</c>.
    /// </summary>
    Subtract = 1,

    /// <summary>
    /// Subtracts source from destination: <c>Dst * DstFactor - Src * SrcFactor</c>.
    /// </summary>
    RevSubtract = 2,

    /// <summary>
    /// Selects the component-wise minimum of source and destination.
    /// </summary>
    Min = 3,

    /// <summary>
    /// Selects the component-wise maximum of source and destination.
    /// </summary>
    Max = 4
}
