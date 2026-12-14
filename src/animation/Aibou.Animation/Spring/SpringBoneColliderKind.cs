namespace Aibou.Animation.Spring;

/// <summary>
/// Identifies the geometric shape of a <see cref="SpringBoneCollider"/>.
/// </summary>
public enum SpringBoneColliderKind
{
    /// <summary>A spherical collision volume centered at <see cref="SpringBoneCollider.CenterA"/>.</summary>
    Sphere = 0,

    /// <summary>A capsule collision volume spanning the line segment from <see cref="SpringBoneCollider.CenterA"/> to <see cref="SpringBoneCollider.CenterB"/>.</summary>
    Capsule = 1,
}
