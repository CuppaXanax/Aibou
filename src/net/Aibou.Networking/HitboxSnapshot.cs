using System.Numerics;

namespace Aibou.Networking;

/// <summary>
/// Represents a single entity's bounding sphere (<see cref="HalfHeight"/> = 0) or capsule (<see cref="HalfHeight"/> &gt; 0) recorded at a specific server <see cref="NetTick"/> for query-based lag compensation.
/// </summary>
public struct HitboxSnapshot : IEquatable<HitboxSnapshot>
{
    /// <summary>The replicated entity identifier owning this hitbox.</summary>
    public NetEntityId NetId;

    /// <summary>The world-space center of the sphere or capsule.</summary>
    public Vector3 Center;

    /// <summary>The unit axis of the capsule segment (defaults to <see cref="Vector3.UnitY"/> when <see cref="HalfHeight"/> &gt; 0).</summary>
    public Vector3 Axis;

    /// <summary>The bounding radius in meters.</summary>
    public float Radius;

    /// <summary>The half-height of the capsule segment in meters (0 for a sphere).</summary>
    public float HalfHeight;

    /// <summary>
    /// Initializes a new instance of the <see cref="HitboxSnapshot"/> struct.
    /// </summary>
    public HitboxSnapshot(
        NetEntityId netId,
        Vector3 center,
        float radius,
        float halfHeight = 0f,
        Vector3? axis = null)
    {
        NetId = netId;
        Center = center;
        Radius = radius;
        HalfHeight = halfHeight;
        Vector3 rawAxis = axis ?? Vector3.UnitY;
        Axis = rawAxis.LengthSquared() > 1e-6f ? Vector3.Normalize(rawAxis) : Vector3.UnitY;
    }

    /// <inheritdoc />
    public readonly bool Equals(HitboxSnapshot other) =>
        NetId == other.NetId &&
        Center.Equals(other.Center) &&
        Axis.Equals(other.Axis) &&
        Radius.Equals(other.Radius) &&
        HalfHeight.Equals(other.HalfHeight);

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is HitboxSnapshot other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() => HashCode.Combine(NetId, Center, Axis, Radius, HalfHeight);

    /// <summary>Determines whether two <see cref="HitboxSnapshot"/> values are equal.</summary>
    public static bool operator ==(HitboxSnapshot left, HitboxSnapshot right) => left.Equals(right);

    /// <summary>Determines whether two <see cref="HitboxSnapshot"/> values are not equal.</summary>
    public static bool operator !=(HitboxSnapshot left, HitboxSnapshot right) => !left.Equals(right);
}
