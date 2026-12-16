namespace Aibou.Cinematics.Animation;

/// <summary>Supported deterministic clip easing functions.</summary>
public enum SequenceEasing
{
    /// <summary>Constant-speed linear progress.</summary>
    Linear,
    /// <summary>Quadratic acceleration from rest.</summary>
    EaseInQuad,
    /// <summary>Quadratic deceleration to rest.</summary>
    EaseOutQuad,
    /// <summary>Quadratic acceleration and deceleration.</summary>
    EaseInOutQuad,
    /// <summary>Cubic smoothstep interpolation.</summary>
    SmoothStep
}
