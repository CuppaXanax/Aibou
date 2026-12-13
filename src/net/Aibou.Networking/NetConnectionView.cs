namespace Aibou.Networking;

/// <summary>
/// Describes a connection's spatial view origin, interest radius, and team visibility mask used by <see cref="INetInterestFilter"/> and <see cref="NetPriorityAccumulator"/>.
/// </summary>
public readonly struct NetConnectionView : IEquatable<NetConnectionView>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="NetConnectionView"/> struct.
    /// </summary>
    /// <param name="connectionId">The connection identifier.</param>
    /// <param name="viewX">The connection's XZ view center X coordinate.</param>
    /// <param name="viewZ">The connection's XZ view center Z coordinate.</param>
    /// <param name="viewRadius">The connection's spatial interest radius in world units.</param>
    /// <param name="teamMask">The connection's team visibility bitmask. Defaults to all teams.</param>
    public NetConnectionView(
        NetConnectionId connectionId,
        float viewX,
        float viewZ,
        float viewRadius,
        uint teamMask = uint.MaxValue)
    {
        ConnectionId = connectionId;
        ViewX = viewX;
        ViewZ = viewZ;
        ViewRadius = viewRadius;
        TeamMask = teamMask;
    }

    /// <summary>Gets the connection identifier.</summary>
    public NetConnectionId ConnectionId { get; }

    /// <summary>Gets the view center X coordinate.</summary>
    public float ViewX { get; }

    /// <summary>Gets the view center Z coordinate.</summary>
    public float ViewZ { get; }

    /// <summary>Gets the spatial interest radius in world units.</summary>
    public float ViewRadius { get; }

    /// <summary>Gets the team visibility bitmask.</summary>
    public uint TeamMask { get; }

    /// <inheritdoc />
    public bool Equals(NetConnectionView other) =>
        ConnectionId == other.ConnectionId &&
        ViewX.Equals(other.ViewX) &&
        ViewZ.Equals(other.ViewZ) &&
        ViewRadius.Equals(other.ViewRadius) &&
        TeamMask == other.TeamMask;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is NetConnectionView other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(ConnectionId, ViewX, ViewZ, ViewRadius, TeamMask);

    /// <summary>Determines whether two <see cref="NetConnectionView"/> values are equal.</summary>
    public static bool operator ==(NetConnectionView left, NetConnectionView right) => left.Equals(right);

    /// <summary>Determines whether two <see cref="NetConnectionView"/> values are not equal.</summary>
    public static bool operator !=(NetConnectionView left, NetConnectionView right) => !left.Equals(right);
}
