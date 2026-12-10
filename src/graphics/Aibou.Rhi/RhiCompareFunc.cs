namespace Aibou.Rhi;

/// <summary>
/// Specifies the comparison function used for depth and stencil tests.
/// </summary>
public enum RhiCompareFunc : byte
{
    Never = 0,
    Less = 1,
    Equal = 2,
    LessEqual = 3,
    Greater = 4,
    NotEqual = 5,
    GreaterEqual = 6,
    Always = 7
}
