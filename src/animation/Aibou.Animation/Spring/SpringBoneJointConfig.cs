using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Animation.Spring;

/// <summary>
/// Blittable per-joint simulation parameters for <see cref="SpringBoneSolver"/>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct SpringBoneJointConfig
{
    /// <summary>The skeleton joint index driven by this spring bone.</summary>
    public int JointIndex;

    /// <summary>Restoring stiffness pulling the tail toward its animated rest orientation.</summary>
    public float Stiffness;

    /// <summary>Velocity damping factor in <c>[0, 1]</c>.</summary>
    public float Drag;

    /// <summary>Magnitude of gravitational acceleration applied to the spring tail.</summary>
    public float GravityPower;

    /// <summary>Normalized world-space gravity direction (defaults to <c>(0, -1, 0)</c> when zero).</summary>
    public Vector3 GravityDirection;

    /// <summary>Collision radius of the simulated tail tip.</summary>
    public float HitRadius;

    /// <summary>Preserved distance between the joint head and simulated tail.</summary>
    public float BoneLength;
}
