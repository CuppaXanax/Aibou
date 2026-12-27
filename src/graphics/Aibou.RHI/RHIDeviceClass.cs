namespace Aibou.RHI;

/// <summary>Coarse device classes derived from reported hardware facts and backend features.</summary>
public enum RHIDeviceClass : byte
{
    /// <summary>Insufficient hardware data to classify the adapter.</summary>
    Unknown,
    /// <summary>Software rasterization adapter.</summary>
    Software,
    /// <summary>Unified-memory, power-constrained graphics device.</summary>
    Mobile,
    /// <summary>Unified-memory integrated graphics device.</summary>
    Integrated,
    /// <summary>Discrete entry-level graphics adapter.</summary>
    Discrete,
    /// <summary>Discrete desktop graphics adapter.</summary>
    HighPerformance
}
