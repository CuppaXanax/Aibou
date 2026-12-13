using System.Runtime.InteropServices;

namespace Aibou.Rhi;

/// <summary>
/// Specifies depth testing and depth write behavior for a graphics pipeline.
/// </summary>
public enum RhiDepthMode : byte
{
    /// <summary>The disabled option.</summary>
    Disabled = 0,
    /// <summary>The read write less equal option.</summary>
    ReadWriteLessEqual = 1,
    /// <summary>The read only less equal option.</summary>
    ReadOnlyLessEqual = 2,
    /// <summary>The write always option.</summary>
    WriteAlways = 3
}
