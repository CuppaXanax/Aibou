using System.Runtime.InteropServices;

namespace Aibou.RHI;

/// <summary>Specifies RHI heap type values.</summary>
public enum RHIHeapType : byte
{
    /// <summary>The default option.</summary>
    Default = 0,
    /// <summary>The upload option.</summary>
    Upload = 1,
    /// <summary>The readback option.</summary>
    Readback = 2
}
