using System.Numerics;

namespace Aibou.Physics;

/// <summary>
/// Represents the complete kinematic and sleep state of a 3D rigid body for batched read/write operations on <see cref="IPhysicsWorld3D"/>.
/// </summary>
public struct BodyState : IEquatable<BodyState>
{
    /// <summary>The world-space body position.</summary>
    public Vector3 Position;

    /// <summary>The world-space body orientation.</summary>
    public Quaternion Rotation;

    /// <summary>The world-space linear velocity in meters per second.</summary>
    public Vector3 LinearVelocity;

    /// <summary>The world-space angular velocity in radians per second.</summary>
    public Vector3 AngularVelocity;

    /// <summary>Whether the body is currently active/awake (<see langword="true"/>) or sleeping/at rest (<see langword="false"/>).</summary>
    public bool Awake;

    /// <summary>
    /// Initializes a new instance of the <see cref="BodyState"/> struct.
    /// </summary>
    public BodyState(
        Vector3 position,
        Quaternion rotation,
        Vector3 linearVelocity,
        Vector3 angularVelocity,
        bool awake)
    {
        Position = position;
        Rotation = rotation;
        LinearVelocity = linearVelocity;
        AngularVelocity = angularVelocity;
        Awake = awake;
    }

    /// <inheritdoc />
    public readonly bool Equals(BodyState other) =>
        Position.Equals(other.Position) &&
        Rotation.Equals(other.Rotation) &&
        LinearVelocity.Equals(other.LinearVelocity) &&
        AngularVelocity.Equals(other.AngularVelocity) &&
        Awake == other.Awake;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is BodyState other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() =>
        HashCode.Combine(Position, Rotation, LinearVelocity, AngularVelocity, Awake);

    /// <summary>Determines whether two <see cref="BodyState"/> values are equal.</summary>
    public static bool operator ==(BodyState left, BodyState right) => left.Equals(right);

    /// <summary>Determines whether two <see cref="BodyState"/> values are not equal.</summary>
    public static bool operator !=(BodyState left, BodyState right) => !left.Equals(right);
}
