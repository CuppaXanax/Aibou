using System.Runtime.InteropServices;

namespace Aibou.Rhi;

/// <summary>Specifies RHI heap type values.</summary>
public enum RhiHeapType : byte
{
    /// <summary>The default option.</summary>
    Default = 0,
    /// <summary>The upload option.</summary>
    Upload = 1,
    /// <summary>The readback option.</summary>
    Readback = 2
}
