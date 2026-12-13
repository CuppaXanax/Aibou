namespace Aibou.Physics;

/// <summary>
/// Selects how a 3D physics joint motor drive actuates its connected rigid bodies.
/// </summary>
public enum JointDriveMode : byte
{
    /// <summary>The joint motor is disabled and applies no drive torque.</summary>
    Off = 0,

    /// <summary>The joint motor drives the child body toward <see cref="JointDrive.TargetLocal"/> using a spring-damper torque controller.</summary>
    Position = 1,

    /// <summary>The joint motor damps relative angular velocity toward zero or a target angular rate.</summary>
    Velocity = 2
}
