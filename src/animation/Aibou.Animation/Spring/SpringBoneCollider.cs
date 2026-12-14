using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Animation.Spring;

/// <summary>
/// Blittable world-space sphere or capsule collider used by <see cref="SpringBoneSolver"/> to prevent secondary-motion penetration.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct SpringBoneCollider
{
    /// <summary>The geometric collider shape.</summary>
    public SpringBoneColliderKind Kind;

    /// <summary>The sphere center or capsule first endpoint in world space.</summary>
    public Vector3 CenterA;

    /// <summary>The capsule second endpoint in world space (unused for spheres).</summary>
    public Vector3 CenterB;

    /// <summary>The collider radius in world units.</summary>
    public float Radius;

    /// <summary>Creates a spherical spring-bone collider in world space.</summary>
    /// <param name="center">World-space sphere center.</param>
    /// <param name="radius">Sphere radius.</param>
    /// <returns>A configured sphere <see cref="SpringBoneCollider"/>.</returns>
    public static SpringBoneCollider CreateSphere(Vector3 center, float radius) => new()
    {
        Kind = SpringBoneColliderKind.Sphere,
        CenterA = center,
        CenterB = center,
        Radius = MathF.Max(0f, radius),
    };

    /// <summary>Creates a capsule spring-bone collider in world space.</summary>
    /// <param name="centerA">First capsule segment endpoint in world space.</param>
    /// <param name="centerB">Second capsule segment endpoint in world space.</param>
    /// <param name="radius">Capsule radius.</param>
    /// <returns>A configured capsule <see cref="SpringBoneCollider"/>.</returns>
    public static SpringBoneCollider CreateCapsule(Vector3 centerA, Vector3 centerB, float radius) => new()
    {
        Kind = SpringBoneColliderKind.Capsule,
        CenterA = centerA,
        CenterB = centerB,
        Radius = MathF.Max(0f, radius),
    };
}
