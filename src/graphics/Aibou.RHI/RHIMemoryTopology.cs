namespace Aibou.RHI;

/// <summary>Describes the memory access topology reported by the graphics backend.</summary>
public enum RHIMemoryTopology : byte
{
    /// <summary>The backend could not determine the topology.</summary>
    Unknown = 0,
    /// <summary>Host-visible memory is shared with device-local memory.</summary>
    Unified = 1,
    /// <summary>Host-visible and device-local memory are separate.</summary>
    Discrete = 2
}
