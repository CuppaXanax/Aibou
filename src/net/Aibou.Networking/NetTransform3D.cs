using System.Numerics;

namespace Aibou.Networking;

/// <summary>
/// Represents a built-in replicated 3D transform component storing quantized world position and unit orientation.
/// </summary>
public struct NetTransform3D : IEquatable<NetTransform3D>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="NetTransform3D"/> struct.
    /// </summary>
    /// <param name="position">The 3D world-space position.</param>
    /// <param name="rotation">The 3D orientation quaternion.</param>
    public NetTransform3D(Vector3 position, Quaternion rotation)
    {
        Position = position;
        Rotation = rotation;
    }

    /// <summary>
    /// Gets or sets the 3D world-space position.
    /// </summary>
    public Vector3 Position { get; set; }

    /// <summary>
    /// Gets or sets the 3D orientation quaternion.
    /// </summary>
    public Quaternion Rotation { get; set; }

    /// <inheritdoc />
    public readonly bool Equals(NetTransform3D other) =>
        Position.Equals(other.Position) && Rotation.Equals(other.Rotation);

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is NetTransform3D other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() => HashCode.Combine(Position, Rotation);

    /// <summary>Determines whether two <see cref="NetTransform3D"/> values are equal.</summary>
    public static bool operator ==(NetTransform3D left, NetTransform3D right) => left.Equals(right);

    /// <summary>Determines whether two <see cref="NetTransform3D"/> values are not equal.</summary>
    public static bool operator !=(NetTransform3D left, NetTransform3D right) => !left.Equals(right);
}
