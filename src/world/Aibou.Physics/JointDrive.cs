using System.Numerics;

namespace Aibou.Physics;

/// <summary>
/// Configures a proportional-derivative angular motor drive on a 3D physics constraint (for example, an active ragdoll limb joint).
/// </summary>
/// <param name="TargetLocal">The desired local rotation of child body B relative to parent body A.</param>
/// <param name="Stiffness">The proportional angular spring stiffness in newton-meters per radian.</param>
/// <param name="Damping">The derivative angular damping coefficient in newton-meter-seconds per radian.</param>
/// <param name="MaxTorque">The maximum clamp magnitude of the applied torque in newton-meters.</param>
/// <param name="Mode">The active <see cref="JointDriveMode"/>.</param>
public readonly record struct JointDrive(
    Quaternion TargetLocal,
    float Stiffness,
    float Damping,
    float MaxTorque,
    JointDriveMode Mode)
{
    /// <summary>
    /// Gets a disabled <see cref="JointDrive"/> preset that applies zero torque.
    /// </summary>
    public static JointDrive Disabled => new(Quaternion.Identity, 0f, 0f, 0f, JointDriveMode.Off);
}
