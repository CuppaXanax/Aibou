using System.Runtime.InteropServices;

namespace Aibou.RHI;

/// <summary>Specifies RHI adapter preference values.</summary>
public enum RHIAdapterPreference : uint
{
    /// <summary>The default option.</summary>
    Default = 0,
    /// <summary>The high performance option.</summary>
    HighPerformance = 1,
    /// <summary>The software option.</summary>
    Software = 2
}
