namespace Aibou.Animation.Rigging;

/// <summary>
/// Describes the value type exposed by a rig control.
/// </summary>
public enum RigControlType
{
    /// <summary>A full position, rotation, and scale transform control.</summary>
    Transform = 0,

    /// <summary>A translation-only 3D position control.</summary>
    Position = 1,

    /// <summary>An orientation-only quaternion rotation control.</summary>
    Rotation = 2,

    /// <summary>A scalar floating-point control (for example IK/FK blend weights or squash factors).</summary>
    Float = 3,

    /// <summary>A boolean toggle control.</summary>
    Bool = 4,
}
