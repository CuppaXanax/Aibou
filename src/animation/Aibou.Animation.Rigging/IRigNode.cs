namespace Aibou.Animation.Rigging;

/// <summary>
/// Represents an executable node in a <see cref="ControlRig"/> forward-solve graph.
/// </summary>
public interface IRigNode
{
    /// <summary>Gets the unique human-readable name of this rig node.</summary>
    string Name { get; }

    /// <summary>Gets or sets a value indicating whether this node executes during rig evaluation.</summary>
    bool Enabled { get; set; }

    /// <summary>
    /// Evaluates this node in place against the rig hierarchy without allocating managed memory.
    /// </summary>
    /// <param name="context">The reusable per-frame evaluation context.</param>
    void Evaluate(RigEvaluationContext context);
}
