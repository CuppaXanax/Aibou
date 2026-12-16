namespace Aibou.Core.Time;

/// <summary>Names the independent timing domains exposed to engine subsystems.</summary>
public enum TimeDomain
{
    /// <summary>Raw host/wall-clock time before clamping.</summary>
    Real,
    /// <summary>Clamped host time that ignores pause and time scale.</summary>
    Unscaled,
    /// <summary>Scaled gameplay simulation time.</summary>
    Simulation,
    /// <summary>Fixed-step simulation time.</summary>
    Fixed,
    /// <summary>Presentation interpolation factor.</summary>
    Interpolation,
    /// <summary>Animation playback time.</summary>
    Animation,
    /// <summary>Network tick time.</summary>
    Network
}
