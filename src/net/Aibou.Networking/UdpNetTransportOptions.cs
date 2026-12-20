namespace Aibou.Networking;

/// <summary>
/// Configures a <see cref="UdpNetTransport"/> server or client endpoint, including required 32-byte ChaCha20-Poly1305 AEAD packet encryption.
/// </summary>
public sealed class UdpNetTransportOptions
{
    /// <summary>
    /// Gets or sets the maximum number of simultaneous client peers for a server transport. Defaults to 64.
    /// </summary>
    public int MaxConnections { get; set; } = 64;

    /// <summary>
    /// Gets or sets the shared 32-bit connect token verified during the stateless challenge-cookie handshake.
    /// </summary>
    public uint ConnectToken { get; set; } = 0xA1B0_0002u;

    /// <summary>
    /// Gets or sets the peer inactivity timeout in seconds. Defaults to 10.
    /// </summary>
    public double TimeoutSeconds { get; set; } = 10.0;

    /// <summary>
    /// Gets or sets the heartbeat send interval in seconds. Defaults to 1.
    /// </summary>
    public double HeartbeatIntervalSeconds { get; set; } = 1.0;

    /// <summary>
    /// Gets or sets an optional shared <see cref="PacketBufferPool"/>.
    /// </summary>
    public PacketBufferPool? BufferPool { get; set; }

    /// <summary>
    /// Gets or sets the required 32-byte symmetric key enabling ChaCha20-Poly1305 AEAD authentication and encryption on all Data, Heartbeat, and Disconnect packets.
    /// </summary>
    public byte[]? EncryptionKey { get; set; }

    /// <summary>
    /// Gets or sets whether to explicitly allow unencrypted UDP for local tests. This is accepted only when the server binds to
    /// a loopback address or the client targets a loopback address. Defaults to <see langword="false"/>.
    /// </summary>
    public bool AllowInsecureForLocalTesting { get; set; }
}
