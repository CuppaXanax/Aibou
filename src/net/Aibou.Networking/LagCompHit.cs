using System.Numerics;

namespace Aibou.Networking;

/// <summary>
/// Represents the result of a successful query-based rewound raycast performed by <see cref="LagCompensator"/>.
/// </summary>
public readonly struct LagCompHit : IEquatable<LagCompHit>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="LagCompHit"/> struct.
    /// </summary>
    public LagCompHit(NetEntityId netId, float distance, Vector3 point, Vector3 normal, NetTick rewoundTick)
    {
        NetId = netId;
        Distance = distance;
        Point = point;
        Normal = normal;
        RewoundTick = rewoundTick;
    }

    /// <summary>Gets the hit entity's <see cref="NetEntityId"/>.</summary>
    public NetEntityId NetId { get; }

    /// <summary>Gets the distance along the ray from the origin to the hit point.</summary>
    public float Distance { get; }

    /// <summary>Gets the world-space intersection point.</summary>
    public Vector3 Point { get; }

    /// <summary>Gets the outward unit surface normal at the hit point.</summary>
    public Vector3 Normal { get; }

    /// <summary>Gets the historical <see cref="NetTick"/> against which the hit was evaluated.</summary>
    public NetTick RewoundTick { get; }

    /// <inheritdoc />
    public bool Equals(LagCompHit other) =>
        NetId == other.NetId &&
        Distance.Equals(other.Distance) &&
        Point.Equals(other.Point) &&
        Normal.Equals(other.Normal) &&
        RewoundTick == other.RewoundTick;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is LagCompHit other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(NetId, Distance, Point, Normal, RewoundTick);

    /// <summary>Determines whether two <see cref="LagCompHit"/> values are equal.</summary>
    public static bool operator ==(LagCompHit left, LagCompHit right) => left.Equals(right);

    /// <summary>Determines whether two <see cref="LagCompHit"/> values are not equal.</summary>
    public static bool operator !=(LagCompHit left, LagCompHit right) => !left.Equals(right);
}
