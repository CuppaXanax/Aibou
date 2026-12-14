namespace Aibou.Animation.Rigging.Modules;

/// <summary>
/// Defines a composable modular rig builder that adds controls, nodes, and backward-solve bindings to a <see cref="ControlRig"/>.
/// </summary>
public interface IRigModule
{
    /// <summary>Gets the human-readable name of this rig module.</summary>
    string Name { get; }

    /// <summary>
    /// Populates <paramref name="rig"/> with controls, solver nodes, and backward-solve mappings.
    /// </summary>
    /// <param name="rig">The target control rig.</param>
    void Build(ControlRig rig);
}
