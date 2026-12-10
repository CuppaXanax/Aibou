namespace Aibou.Rhi;

/// <summary>
/// Specifies the stencil buffer operation performed when a stencil or depth test passes or fails.
/// </summary>
public enum RhiStencilOp : byte
{
    Keep = 0,
    Zero = 1,
    Replace = 2,
    IncrementClamp = 3,
    DecrementClamp = 4,
    Invert = 5,
    IncrementWrap = 6,
    DecrementWrap = 7
}
