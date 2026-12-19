using System.Numerics;

namespace Aibou.Content.Assets;

/// <summary>Joint-local sphere when Tail equals Offset, otherwise a capsule.</summary>
public readonly record struct AvatarCollider(int JointIndex, Vector3 Offset, Vector3 Tail, float Radius);
