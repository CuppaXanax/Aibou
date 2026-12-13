namespace Aibou.Rhi;

/// <summary>
/// Specifies the comparison function used for depth and stencil tests.
/// </summary>
public enum RhiCompareFunc : byte
{
    /// <summary>The never option.</summary>
    Never = 0,
    /// <summary>The less option.</summary>
    Less = 1,
    /// <summary>The equal option.</summary>
    Equal = 2,
    /// <summary>The less equal option.</summary>
    LessEqual = 3,
    /// <summary>The greater option.</summary>
    Greater = 4,
    /// <summary>The not equal option.</summary>
    NotEqual = 5,
    /// <summary>The greater equal option.</summary>
    GreaterEqual = 6,
    /// <summary>The always option.</summary>
    Always = 7
}
