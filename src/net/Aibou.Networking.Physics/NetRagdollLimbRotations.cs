using System.Numerics;
using System.Runtime.CompilerServices;

namespace Aibou.Networking.Physics;

/// <summary>
/// Fixed-capacity inline array storing up to 16 local limb rotations for a <see cref="NetRagdoll"/> without heap allocations or unsafe pointers.
/// </summary>
[InlineArray(NetRagdoll.MaxLimbs)]
public struct NetRagdollLimbRotations
{
    private Quaternion _element0;
}
