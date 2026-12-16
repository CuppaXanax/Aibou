namespace Aibou.Animation;

/// <summary>Chooses the timing domain used to advance animation instances.</summary>
public enum AnimationUpdatePolicy
{
    /// <summary>Advance from scaled simulation time.</summary>
    Simulation,
    /// <summary>Advance from clamped unscaled time.</summary>
    Unscaled,
    /// <summary>Do not advance automatically.</summary>
    Manual
}
