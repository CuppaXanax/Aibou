using System.Numerics;

namespace Aibou.Content.Assets;

/// <summary>Local translation and rotation deltas relative to the animated pose.</summary>
public readonly record struct AvatarBoneBind(int JointIndex, Vector3 Translation, Quaternion Rotation);
