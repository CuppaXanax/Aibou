namespace Aibou.Animation.Rigging;

/// <summary>
/// Describes the viewport gizmo primitive used to visualize a rig control.
/// </summary>
public enum RigGizmoShape
{
    /// <summary>A wireframe or solid box gizmo.</summary>
    Box = 0,

    /// <summary>A sphere gizmo.</summary>
    Sphere = 1,

    /// <summary>A circular ring gizmo.</summary>
    Circle = 2,

    /// <summary>A directional arrow gizmo.</summary>
    Arrow = 3,

    /// <summary>A pyramid gizmo.</summary>
    Pyramid = 4,
}
