namespace Aibou.Animation.Rigging;

/// <summary>
/// Carries per-frame evaluation state passed to every <see cref="IRigNode"/> during <see cref="ControlRig.Evaluate"/>.
/// Owned and reused by <see cref="ControlRig"/> to preserve zero steady-state allocations.
/// </summary>
public sealed class RigEvaluationContext
{
    /// <summary>
    /// Initializes a new <see cref="RigEvaluationContext"/> bound to <paramref name="hierarchy"/>.
    /// </summary>
    /// <param name="hierarchy">The rig hierarchy being evaluated.</param>
    public RigEvaluationContext(RigHierarchy hierarchy)
    {
        ArgumentNullException.ThrowIfNull(hierarchy);
        Hierarchy = hierarchy;
    }

    /// <summary>Gets the rig hierarchy being evaluated.</summary>
    public RigHierarchy Hierarchy { get; }

    /// <summary>Gets the frame delta time in seconds.</summary>
    public float DeltaTime { get; internal set; }

    /// <summary>Gets the total elapsed evaluation time in seconds.</summary>
    public float ElapsedTime { get; internal set; }
}
