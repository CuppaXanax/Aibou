using System.Runtime.InteropServices;

namespace Aibou.Rhi;

/// <summary>
/// Specifies depth testing and depth write behavior for a graphics pipeline.
/// </summary>
public enum RhiDepthMode : byte
{
    Disabled = 0,
    ReadWriteLessEqual = 1,
    ReadOnlyLessEqual = 2,
    WriteAlways = 3
}
