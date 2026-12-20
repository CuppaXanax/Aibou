using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Security.Cryptography;
using Aibou.Core.Memory;

namespace Aibou.Networking;

/// <summary>
/// Non-blocking UDP implementation of <see cref="INetTransport"/> using <see cref="Socket"/> with preallocated receive/send buffers, stateless challenge-cookie handshake (<c>ConnectRequest</c>/<c>ConnectChallenge</c>/<c>ConnectResponse</c>/<c>ConnectAccept</c>/<c>Disconnect</c>), per-session 64-bit salt authentication, per-peer <see cref="SocketAddress"/> mapping, heartbeat timeouts, and zero steady-state allocations.
/// Throws <see cref="PlatformNotSupportedException"/> if constructed on <c>browser-wasm</c> while keeping <c>Aibou.Networking</c> 100% browser-wasm compilable.
/// </summary>
public sealed partial class UdpNetTransport : INetTransport
{
    private const uint ProtocolMagic = 0xA1B0_5544u;
    private const byte PacketConnectRequest = 0x01;
    private const byte PacketConnectChallenge = 0x02;
    private const byte PacketConnectResponse = 0x03;
    private const byte PacketConnectAccept = 0x04;
    private const byte PacketDisconnect = 0x05;
    private const byte PacketHeartbeat = 0x06;
    private const byte PacketData = 0x07;

    private const int ConnectRequestSize = 17;   // [type:1][magic:4][token:4][clientSalt:8]
    private const int ConnectChallengeSize = 21; // [type:1][magic:4][cookie:8][clientSalt:8]
    private const int ConnectResponseSize = 25;  // [type:1][magic:4][token:4][clientSalt:8][cookie:8]
    private const int ConnectAcceptSize = 17;    // [type:1][magic:4][connId:4][sessionSalt:8]
    private const int AeadConnectAcceptSize = 41; // [type:1][magic:4][connId:4][sessionSalt:8][serverSalt:8][hmacTag:16]
    private const int ConnectAcceptMacSize = 16;
    private const int ControlSize = 17;          // [type:1][magic:4][connId:4][sessionSalt:8]
    private const int DataHeaderSize = 10;       // [type:1][channel:1][sessionSalt:8]
    private const int AeadTagSize = 16;
    private const int AeadNonceSize = 12;
    private const int AeadDataHeaderSize = 18;   // [type:1][channel:1][sessionSalt:8][counter:8]
    private const int AeadControlHeaderSize = 17; // [type:1][sessionSalt:8][counter:8]
    private const int AeadControlPlaintextSize = 8; // [magic:4][connId:4]
    private const int AeadControlPacketSize = AeadControlHeaderSize + AeadControlPlaintextSize + AeadTagSize;
    private const int EncryptionKeySize = 32;

    private enum ClientHandshakeState : byte
    {
        SendingRequest = 0,
        SendingResponse = 1,
        Connected = 2
    }

    private readonly Socket _socket;
    private readonly PacketBufferPool _pool;
    private readonly bool _ownsPool;
    private readonly SpscRing<NetTransportEvent> _events;
    private readonly byte[] _recvBuffer;
    private readonly byte[] _sendBuffer;
    private readonly SocketAddress _recvAddress;
    private readonly PeerSlot[] _peers;
    private readonly uint _connectToken;
    private readonly long _heartbeatIntervalTicks;
    private readonly long _timeoutTicks;
    private readonly long _connectRetryTicks;
    private readonly long _cookieBucketTicks;
    private readonly long _maintenanceIntervalTicks;
    private readonly long _challengeExpireTicks;
    private readonly ulong _serverSecret0;
    private readonly ulong _serverSecret1;
    private readonly byte[]? _psk;

    private ulong _clientSalt;
    private ulong _saltRngState;
    private ulong _challengeCookie;
    private long _lastConnectSendTicks;
    private long _challengeReceivedTicks;
    private long _lastMaintenanceTicks;
    private long _rejectedPacketCount;
    private ClientHandshakeState _handshakeState;
    private bool _clientConnected;
    private bool _userDisconnected;
    private bool _disposed;

    private struct PeerSlot
    {
        public bool Active;
        public NetConnectionId ConnectionId;
        public SocketAddress Address;
        public long LastReceivedTicks;
        public long LastSentTicks;
        public ulong ClientSalt;
        public ulong ServerSalt;
        public ulong SessionSalt;
        public ulong SendCounter;
        public ulong MaxReceivedCounter;
        public ulong ReplayWindowMask;
        public ChaCha20Poly1305? SendAead;
        public ChaCha20Poly1305? RecvAead;
    }

    private UdpNetTransport(
        bool isServer,
        Socket socket,
        int maxConnections,
        uint connectToken,
        double heartbeatIntervalSeconds,
        double timeoutSeconds,
        PacketBufferPool? bufferPool,
        SocketAddress? remoteServerAddress,
        ReadOnlySpan<byte> encryptionKey)
    {
        IsServer = isServer;
        _socket = socket;
        _pool = bufferPool ?? new PacketBufferPool(capacity: 2048);
        _ownsPool = bufferPool is null;
        _events = new SpscRing<NetTransportEvent>(2048);
        _recvBuffer = new byte[_pool.BufferSize + AeadDataHeaderSize + AeadTagSize + 32];
        _sendBuffer = new byte[_pool.BufferSize + AeadDataHeaderSize + AeadTagSize + 32];
        _recvAddress = new SocketAddress(socket.AddressFamily);
        _connectToken = connectToken;
        _heartbeatIntervalTicks = (long)(heartbeatIntervalSeconds * Stopwatch.Frequency);
        _timeoutTicks = (long)(timeoutSeconds * Stopwatch.Frequency);
        _connectRetryTicks = (long)(0.1 * Stopwatch.Frequency);
        _cookieBucketTicks = 10L * Stopwatch.Frequency;
        _challengeExpireTicks = 2L * Stopwatch.Frequency;

        if (!encryptionKey.IsEmpty)
        {
            if (encryptionKey.Length != EncryptionKeySize)
            {
                throw new ArgumentException($"EncryptionKey must be exactly {EncryptionKeySize} bytes.", nameof(encryptionKey));
            }

            if (OperatingSystem.IsBrowser() || !ChaCha20Poly1305.IsSupported)
            {
                throw new PlatformNotSupportedException("ChaCha20Poly1305 AEAD is not supported on this platform.");
            }

            _psk = encryptionKey.ToArray();
        }

        long fiftyMs = System.Math.Max(1L, Stopwatch.Frequency / 20L);
        long minPeriod = System.Math.Min(_heartbeatIntervalTicks, _timeoutTicks);
        _maintenanceIntervalTicks = System.Math.Max(1L, System.Math.Min(fiftyMs, minPeriod / 4L));

        Span<byte> randomBytes = stackalloc byte[32];
        RandomNumberGenerator.Fill(randomBytes);
        _serverSecret0 = BinaryPrimitives.ReadUInt64LittleEndian(randomBytes.Slice(0, 8));
        _serverSecret1 = BinaryPrimitives.ReadUInt64LittleEndian(randomBytes.Slice(8, 8));
        _saltRngState = BinaryPrimitives.ReadUInt64LittleEndian(randomBytes.Slice(16, 8)) | 1UL;
        _clientSalt = BinaryPrimitives.ReadUInt64LittleEndian(randomBytes.Slice(24, 8)) | 1UL;

        LocalPort = _socket.LocalEndPoint is IPEndPoint ep ? ep.Port : 0;

        _peers = new PeerSlot[maxConnections + 1];
        for (int i = 1; i <= maxConnections; i++)
        {
            _peers[i] = new PeerSlot
            {
                Active = false,
                ConnectionId = new NetConnectionId((uint)i),
                Address = new SocketAddress(socket.AddressFamily)
            };
        }

        long now = Stopwatch.GetTimestamp();
        _lastMaintenanceTicks = now;

        if (!isServer && remoteServerAddress is not null)
        {
            CopySocketAddress(remoteServerAddress, _peers[1].Address);
            _peers[1].LastReceivedTicks = now;
            _peers[1].LastSentTicks = now;
            _handshakeState = ClientHandshakeState.SendingRequest;
            SendConnectRequest(now);
        }
    }

    /// <inheritdoc />
    public bool IsServer { get; }

    /// <inheritdoc />
    public PacketBufferPool BufferPool => _pool;

    /// <summary>
    /// Gets the local UDP port bound by this transport (useful when binding to ephemeral port <c>0</c>).
    /// </summary>
    public int LocalPort { get; }

    /// <summary>
    /// Gets a value indicating whether a client transport has completed its handshake with the server.
    /// </summary>
    public bool IsConnected => !IsServer && _clientConnected;

    /// <summary>
    /// Gets a value indicating whether ChaCha20-Poly1305 AEAD packet authentication and encryption is enabled.
    /// </summary>
    public bool IsEncrypted => _psk is not null;

    /// <summary>
    /// Gets the number of packets silently rejected due to AEAD authentication failure or replay detection.
    /// </summary>
    public long RejectedPacketCount => _rejectedPacketCount;

    /// <summary>
    /// Gets the number of currently active authenticated peer slots.
    /// </summary>
    public int ActivePeerCount
    {
        get
        {
            int count = 0;
            for (int i = 1; i < _peers.Length; i++)
            {
                if (_peers[i].Active)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>
    /// Legacy server factory retained for source compatibility. It throws because this overload cannot supply the key required for secure UDP.
    /// </summary>
    /// <param name="bindAddress">The local IPv4 or IPv6 address to bind. IPv4 uses dual-stack sockets when available.</param>
    /// <param name="port">The local UDP port, or <c>0</c> for an OS-assigned ephemeral port.</param>
    /// <param name="maxConnections">The maximum number of simultaneous client peers. Defaults to 64.</param>
    /// <param name="connectToken">The shared 32-bit connect token verified during handshake.</param>
    /// <param name="timeoutSeconds">Peer inactivity timeout in seconds. Defaults to 10.</param>
    /// <param name="heartbeatIntervalSeconds">Heartbeat send interval in seconds. Defaults to 1.</param>
    /// <param name="bufferPool">Optional shared <see cref="PacketBufferPool"/>.</param>
    public static UdpNetTransport CreateServer(
        IPAddress bindAddress,
        int port,
        int maxConnections = 64,
        uint connectToken = 0xA1B0_0002u,
        double timeoutSeconds = 10.0,
        double heartbeatIntervalSeconds = 1.0,
        PacketBufferPool? bufferPool = null)
    {
        ThrowIfBrowser();
        ArgumentNullException.ThrowIfNull(bindAddress);
        ArgumentOutOfRangeException.ThrowIfNegative(port);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxConnections);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timeoutSeconds);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(heartbeatIntervalSeconds);

        throw new InvalidOperationException(
            "UDP encryption is required. Use the UdpNetTransportOptions overload with a 32-byte EncryptionKey; " +
            "local tests may explicitly set AllowInsecureForLocalTesting on loopback.");
    }

    /// <summary>
    /// Creates a non-blocking dual-stack UDP server transport configured with <paramref name="options"/>.
    /// </summary>
    public static UdpNetTransport CreateServer(
        IPAddress bindAddress,
        int port,
        UdpNetTransportOptions options)
    {
        ThrowIfBrowser();
        ArgumentNullException.ThrowIfNull(bindAddress);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegative(port);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaxConnections);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.TimeoutSeconds);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.HeartbeatIntervalSeconds);

        ReadOnlySpan<byte> key = ValidateEncryptionKey(options, bindAddress);

        Socket socket = CreateUdpSocket(bindAddress, port);
        try
        {
            return new UdpNetTransport(
                isServer: true,
                socket: socket,
                maxConnections: options.MaxConnections,
                connectToken: options.ConnectToken,
                heartbeatIntervalSeconds: options.HeartbeatIntervalSeconds,
                timeoutSeconds: options.TimeoutSeconds,
                bufferPool: options.BufferPool,
                remoteServerAddress: null,
                encryptionKey: key);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Legacy client factory retained for source compatibility. It throws because this overload cannot supply the key required for secure UDP.
    /// </summary>
    public static UdpNetTransport CreateClient(
        IPAddress serverAddress,
        int serverPort,
        uint connectToken = 0xA1B0_0002u,
        double timeoutSeconds = 10.0,
        double heartbeatIntervalSeconds = 1.0,
        PacketBufferPool? bufferPool = null)
    {
        ThrowIfBrowser();
        ArgumentNullException.ThrowIfNull(serverAddress);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(serverPort);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(serverPort, 65535);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timeoutSeconds);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(heartbeatIntervalSeconds);

        throw new InvalidOperationException(
            "UDP encryption is required. Use the UdpNetTransportOptions overload with a 32-byte EncryptionKey; " +
            "local tests may explicitly set AllowInsecureForLocalTesting on loopback.");
    }

    /// <summary>
    /// Creates a non-blocking UDP client transport configured with <paramref name="options"/>.
    /// </summary>
    public static UdpNetTransport CreateClient(
        IPAddress serverAddress,
        int serverPort,
        UdpNetTransportOptions options)
    {
        ThrowIfBrowser();
        ArgumentNullException.ThrowIfNull(serverAddress);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(serverPort);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(serverPort, 65535);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.TimeoutSeconds);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.HeartbeatIntervalSeconds);

        ReadOnlySpan<byte> key = ValidateEncryptionKey(options, serverAddress);

        IPAddress remote = ToSocketAddress(serverAddress);
        Socket socket = CreateUdpSocket(IPAddress.Any, 0);
        try
        {
            SocketAddress remoteAddr = new IPEndPoint(remote, serverPort).Serialize();
            return new UdpNetTransport(
                isServer: false,
                socket: socket,
                maxConnections: 1,
                connectToken: options.ConnectToken,
                heartbeatIntervalSeconds: options.HeartbeatIntervalSeconds,
                timeoutSeconds: options.TimeoutSeconds,
                bufferPool: options.BufferPool,
                remoteServerAddress: remoteAddr,
                encryptionKey: key);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static ReadOnlySpan<byte> ValidateEncryptionKey(UdpNetTransportOptions options, IPAddress localOrRemoteAddress)
    {
        byte[]? key = options.EncryptionKey;
        if (key is { Length: > 0 })
        {
            if (key.Length != EncryptionKeySize)
            {
                throw new ArgumentException($"EncryptionKey must be exactly {EncryptionKeySize} bytes.", nameof(options));
            }

            return key;
        }

        if (!options.AllowInsecureForLocalTesting)
        {
            throw new ArgumentException(
                $"EncryptionKey is required for UDP. Set {nameof(UdpNetTransportOptions.AllowInsecureForLocalTesting)} " +
                "only for loopback tests.",
                nameof(options));
        }

        if (!IsLoopbackAddress(localOrRemoteAddress))
        {
            throw new ArgumentException(
                $"{nameof(UdpNetTransportOptions.AllowInsecureForLocalTesting)} is permitted only for loopback endpoints.",
                nameof(options));
        }

        return ReadOnlySpan<byte>.Empty;
    }

    private static bool IsLoopbackAddress(IPAddress address) =>
        IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);

    private static IPAddress ToSocketAddress(IPAddress address)
    {
        if (!Socket.OSSupportsIPv6)
        {
            if (address.IsIPv4MappedToIPv6)
            {
                return address.MapToIPv4();
            }
            if (address.AddressFamily != AddressFamily.InterNetwork)
            {
                throw new PlatformNotSupportedException("An IPv6 UDP endpoint requires IPv6 support.");
            }
            return address;
        }

        if (address.Equals(IPAddress.Any))
        {
            return IPAddress.IPv6Any;
        }

        return address.AddressFamily == AddressFamily.InterNetwork ? address.MapToIPv6() : address;
    }

    /// <inheritdoc />
    public void Disconnect(NetConnectionId connectionId)
    {
        if (_disposed)
        {
            return;
        }

        if (!IsServer)
        {
            _userDisconnected = true;
        }

        if (!connectionId.IsValid || connectionId.Value >= (uint)_peers.Length)
        {
            return;
        }

        ref PeerSlot peer = ref _peers[connectionId.Value];
        if (!peer.Active)
        {
            return;
        }

        SendControlPacket(PacketDisconnect, ref peer);

        ClearPeerSession(ref peer);
        if (!IsServer)
        {
            _clientConnected = false;
        }

        _events.TryEnqueue(new NetTransportEvent(NetTransportEventKind.Disconnected, connectionId, NetChannelKind.Control));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        for (int i = 1; i < _peers.Length; i++)
        {
            if (_peers[i].Active)
            {
                Disconnect(_peers[i].ConnectionId);
            }
            else
            {
                DisposePeerAead(ref _peers[i]);
            }
        }

        _disposed = true;
        _socket.Dispose();
        if (_psk is not null)
        {
            CryptographicOperations.ZeroMemory(_psk);
        }

        while (_events.TryDequeue(out NetTransportEvent ev))
        {
            if (ev.Kind == NetTransportEventKind.Data)
            {
                ev.Packet.Release();
            }
        }

        if (_ownsPool)
        {
            _pool.Dispose();
        }
    }




















    private static void ComputeConnectAcceptMac(
        ReadOnlySpan<byte> psk,
        ReadOnlySpan<byte> header25,
        ulong clientSalt,
        Span<byte> destination16)
    {
        Span<byte> macInput = stackalloc byte[33];
        header25.CopyTo(macInput.Slice(0, 25));
        BinaryPrimitives.WriteUInt64LittleEndian(macInput.Slice(25, 8), clientSalt);

        Span<byte> fullMac = stackalloc byte[32];
        HMACSHA256.HashData(psk, macInput, fullMac);
        fullMac.Slice(0, ConnectAcceptMacSize).CopyTo(destination16);
    }














}
