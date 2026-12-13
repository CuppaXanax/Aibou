using System.Numerics;

namespace Aibou.Networking.Physics;

/// <summary>
/// Unmanaged replicated 3D rigid-body physics state component capturing quantized pose, velocities, and sleep status.
/// </summary>
public struct NetBodyState : IEquatable<NetBodyState>
{
    /// <summary>The world-space body position.</summary>
    public Vector3 Position;

    /// <summary>The world-space body orientation.</summary>
    public Quaternion Rotation;

    /// <summary>The world-space linear velocity in meters per second.</summary>
    public Vector3 LinearVelocity;

    /// <summary>The world-space angular velocity in radians per second.</summary>
    public Vector3 AngularVelocity;

    /// <summary>Whether the body is sleeping / at rest on the authoritative server.</summary>
    public bool AtRest;

    /// <summary>The authoritative server simulation tick when this body snapshot was captured.</summary>
    public NetTick SnapshotTick;

    /// <summary>
    /// Initializes a new instance of the <see cref="NetBodyState"/> struct.
    /// </summary>
    public NetBodyState(
        Vector3 position,
        Quaternion rotation,
        Vector3 linearVelocity,
        Vector3 angularVelocity,
        bool atRest)
        : this(position, rotation, linearVelocity, angularVelocity, atRest, default)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="NetBodyState"/> struct with an explicit <see cref="SnapshotTick"/>.
    /// </summary>
    public NetBodyState(
        Vector3 position,
        Quaternion rotation,
        Vector3 linearVelocity,
        Vector3 angularVelocity,
        bool atRest,
        NetTick snapshotTick)
    {
        Position = position;
        Rotation = rotation;
        LinearVelocity = linearVelocity;
        AngularVelocity = angularVelocity;
        AtRest = atRest;
        SnapshotTick = snapshotTick;
    }

    /// <inheritdoc />
    public readonly bool Equals(NetBodyState other) =>
        Position.Equals(other.Position) &&
        Rotation.Equals(other.Rotation) &&
        LinearVelocity.Equals(other.LinearVelocity) &&
        AngularVelocity.Equals(other.AngularVelocity) &&
        AtRest == other.AtRest &&
        SnapshotTick == other.SnapshotTick;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is NetBodyState other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() =>
        HashCode.Combine(Position, Rotation, LinearVelocity, AngularVelocity, AtRest, SnapshotTick);

    /// <summary>Determines whether two <see cref="NetBodyState"/> values are equal.</summary>
    public static bool operator ==(NetBodyState left, NetBodyState right) => left.Equals(right);

    /// <summary>Determines whether two <see cref="NetBodyState"/> values are not equal.</summary>
    public static bool operator !=(NetBodyState left, NetBodyState right) => !left.Equals(right);
}
