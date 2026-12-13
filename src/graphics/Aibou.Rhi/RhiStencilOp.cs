namespace Aibou.Rhi;

/// <summary>
/// Specifies the stencil buffer operation performed when a stencil or depth test passes or fails.
/// </summary>
public enum RhiStencilOp : byte
{
    /// <summary>The keep option.</summary>
    Keep = 0,
    /// <summary>The zero option.</summary>
    Zero = 1,
    /// <summary>The replace option.</summary>
    Replace = 2,
    /// <summary>The increment clamp option.</summary>
    IncrementClamp = 3,
    /// <summary>The decrement clamp option.</summary>
    DecrementClamp = 4,
    /// <summary>The invert option.</summary>
    Invert = 5,
    /// <summary>The increment wrap option.</summary>
    IncrementWrap = 6,
    /// <summary>The decrement wrap option.</summary>
    DecrementWrap = 7
}
