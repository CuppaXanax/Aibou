using System.Numerics;

namespace Aibou.Content.Assets;

/// <summary>First-person view settings.</summary>
public sealed class AvatarFirstPerson
{
    /// <summary>View origin joint, or -1 if unavailable.</summary>
    public int JointIndex { get; init; } = -1;
    /// <summary>Joint-local view offset in meters.</summary>
    public Vector3 Offset { get; init; }
    /// <summary>Explicit visibility annotations.</summary>
    public AvatarMeshAnnotation[] Annotations { get; init; } = [];
}
