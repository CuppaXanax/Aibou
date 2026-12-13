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
public sealed class UdpNetTransport : INetTransport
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
        _recvAddress = new SocketAddress(AddressFamily.InterNetwork);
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
                Address = new SocketAddress(AddressFamily.InterNetwork)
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
    /// Creates a non-blocking UDP server transport bound to <paramref name="bindAddress"/> and <paramref name="port"/>.
    /// </summary>
    /// <param name="bindAddress">The local IPv4 address to bind (e.g., <see cref="IPAddress.Loopback"/> or <see cref="IPAddress.Any"/>).</param>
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

        Socket socket = CreateUdpSocket(bindAddress, port);
        return new UdpNetTransport(
            isServer: true,
            socket: socket,
            maxConnections: maxConnections,
            connectToken: connectToken,
            heartbeatIntervalSeconds: heartbeatIntervalSeconds,
            timeoutSeconds: timeoutSeconds,
            bufferPool: bufferPool,
            remoteServerAddress: null,
            encryptionKey: ReadOnlySpan<byte>.Empty);
    }

    /// <summary>
    /// Creates a non-blocking UDP server transport configured with <paramref name="options"/>, including optional 32-byte ChaCha20-Poly1305 AEAD encryption.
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

        ReadOnlySpan<byte> key = options.EncryptionKey is null ? ReadOnlySpan<byte>.Empty : options.EncryptionKey;
        if (!key.IsEmpty && key.Length != EncryptionKeySize)
        {
            throw new ArgumentException($"EncryptionKey must be exactly {EncryptionKeySize} bytes.", nameof(options));
        }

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
    /// Creates a non-blocking UDP client transport targeting <paramref name="serverAddress"/>:<paramref name="serverPort"/> and initiates the connect-token handshake.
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

        Socket socket = CreateUdpSocket(IPAddress.Any, 0);
        SocketAddress remoteAddr = new IPEndPoint(serverAddress, serverPort).Serialize();
        return new UdpNetTransport(
            isServer: false,
            socket: socket,
            maxConnections: 1,
            connectToken: connectToken,
            heartbeatIntervalSeconds: heartbeatIntervalSeconds,
            timeoutSeconds: timeoutSeconds,
            bufferPool: bufferPool,
            remoteServerAddress: remoteAddr,
            encryptionKey: ReadOnlySpan<byte>.Empty);
    }

    /// <summary>
    /// Creates a non-blocking UDP client transport configured with <paramref name="options"/>, including optional 32-byte ChaCha20-Poly1305 AEAD encryption.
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

        ReadOnlySpan<byte> key = options.EncryptionKey is null ? ReadOnlySpan<byte>.Empty : options.EncryptionKey;
        if (!key.IsEmpty && key.Length != EncryptionKeySize)
        {
            throw new ArgumentException($"EncryptionKey must be exactly {EncryptionKeySize} bytes.", nameof(options));
        }

        Socket socket = CreateUdpSocket(IPAddress.Any, 0);
        SocketAddress remoteAddr = new IPEndPoint(serverAddress, serverPort).Serialize();
        try
        {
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

    /// <inheritdoc />
    public bool TryPollEvent(out NetTransportEvent transportEvent)
    {
        if (_disposed)
        {
            transportEvent = default;
            return false;
        }

        // N7: Drain already-queued events in O(1) without pumping/scanning peers on every event.
        if (_events.TryDequeue(out transportEvent))
        {
            return true;
        }

        PumpSocket();
        return _events.TryDequeue(out transportEvent);
    }

    /// <inheritdoc />
    public bool TrySend(NetConnectionId connectionId, NetChannelKind channel, ReadOnlySpan<byte> payload)
    {
        if (_disposed || !connectionId.IsValid || connectionId.Value >= (uint)_peers.Length)
        {
            return false;
        }

        ref PeerSlot peer = ref _peers[connectionId.Value];
        if (!peer.Active)
        {
            return false;
        }

        if (_psk is not null)
        {
            ChaCha20Poly1305? sendAead = peer.SendAead;
            if (sendAead is null)
            {
                return false;
            }

            int totalLength = AeadDataHeaderSize + payload.Length + AeadTagSize;
            if (totalLength > _sendBuffer.Length)
            {
                return false;
            }

            ulong counter = ++peer.SendCounter;
            Span<byte> aad = _sendBuffer.AsSpan(0, AeadDataHeaderSize);
            aad[0] = PacketData;
            aad[1] = (byte)channel;
            BinaryPrimitives.WriteUInt64LittleEndian(aad.Slice(2, 8), peer.SessionSalt);
            BinaryPrimitives.WriteUInt64LittleEndian(aad.Slice(10, 8), counter);

            Span<byte> nonce = stackalloc byte[AeadNonceSize];
            WriteNonce(nonce, counter);

            Span<byte> ciphertext = _sendBuffer.AsSpan(AeadDataHeaderSize, payload.Length);
            Span<byte> tag = _sendBuffer.AsSpan(AeadDataHeaderSize + payload.Length, AeadTagSize);
            sendAead.Encrypt(nonce, payload, ciphertext, tag, aad);

            if (TrySendRaw(_sendBuffer.AsSpan(0, totalLength), peer.Address))
            {
                peer.LastSentTicks = Stopwatch.GetTimestamp();
                return true;
            }

            return false;
        }

        if (payload.Length + DataHeaderSize > _sendBuffer.Length)
        {
            return false;
        }

        _sendBuffer[0] = PacketData;
        _sendBuffer[1] = (byte)channel;
        BinaryPrimitives.WriteUInt64LittleEndian(_sendBuffer.AsSpan(2, 8), peer.SessionSalt);
        payload.CopyTo(_sendBuffer.AsSpan(DataHeaderSize));

        if (TrySendRaw(_sendBuffer.AsSpan(0, payload.Length + DataHeaderSize), peer.Address))
        {
            peer.LastSentTicks = Stopwatch.GetTimestamp();
            return true;
        }

        return false;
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

    private void PumpSocket()
    {
        long now = Stopwatch.GetTimestamp();

        // Drain available non-blocking datagrams (0 B allocations via SocketAddress reuse).
        // B3: Only SocketError.WouldBlock ends the drain loop; oversized (MessageSize),
        // ICMP ConnectionReset, or other transient per-datagram SocketExceptions continue cleanly.
        int maxReads = 256;
        while (maxReads-- > 0 && _socket.Available > 0)
        {
            int received;
            try
            {
                _recvAddress.Size = _recvAddress.Buffer.Length;
                received = _socket.ReceiveFrom(_recvBuffer.AsSpan(), SocketFlags.None, _recvAddress);
            }
            catch (SocketException ex)
            {
                if (ex.SocketErrorCode == SocketError.WouldBlock)
                {
                    break;
                }

                continue;
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            if (received <= 0)
            {
                break;
            }

            HandleDatagram(_recvBuffer.AsSpan(0, received), _recvAddress, now);
        }

        if (!IsServer && !_clientConnected)
        {
            // N6: Do not auto-reconnect after an explicit Disconnect().
            if (_userDisconnected)
            {
                return;
            }

            if (_handshakeState == ClientHandshakeState.SendingResponse)
            {
                if (now - _challengeReceivedTicks >= _challengeExpireTicks)
                {
                    _handshakeState = ClientHandshakeState.SendingRequest;
                    _clientSalt = GenerateFreshClientSalt();
                    SendConnectRequest(now);
                }
                else if (now - _lastConnectSendTicks >= _connectRetryTicks)
                {
                    SendConnectResponse(now);
                }
            }
            else if (now - _lastConnectSendTicks >= _connectRetryTicks)
            {
                SendConnectRequest(now);
            }

            return;
        }

        // N7: Rate-limit peer heartbeat and timeout scans rather than scanning all peers on every poll.
        if (now - _lastMaintenanceTicks < _maintenanceIntervalTicks)
        {
            return;
        }

        _lastMaintenanceTicks = now;

        // Maintain heartbeats and timeout inactive peers.
        for (int i = 1; i < _peers.Length; i++)
        {
            ref PeerSlot peer = ref _peers[i];
            if (!peer.Active)
            {
                continue;
            }

            if (now - peer.LastReceivedTicks >= _timeoutTicks)
            {
                ClearPeerSession(ref peer);
                if (!IsServer)
                {
                    _clientConnected = false;
                    _handshakeState = ClientHandshakeState.SendingRequest;
                    _clientSalt = GenerateFreshClientSalt();
                    _challengeCookie = 0UL;
                }

                _events.TryEnqueue(new NetTransportEvent(NetTransportEventKind.Disconnected, peer.ConnectionId, NetChannelKind.Control));
                continue;
            }

            if (now - peer.LastSentTicks >= _heartbeatIntervalTicks)
            {
                SendControlPacket(PacketHeartbeat, ref peer);
                peer.LastSentTicks = now;
            }
        }
    }

    private void HandleDatagram(ReadOnlySpan<byte> datagram, SocketAddress sender, long now)
    {
        byte packetType = datagram[0];
        switch (packetType)
        {
            case PacketConnectRequest:
                HandleConnectRequest(datagram, sender, now);
                break;
            case PacketConnectChallenge:
                HandleConnectChallenge(datagram, sender, now);
                break;
            case PacketConnectResponse:
                HandleConnectResponse(datagram, sender, now);
                break;
            case PacketConnectAccept:
                HandleConnectAccept(datagram, sender, now);
                break;
            case PacketDisconnect:
                HandleDisconnect(datagram, sender);
                break;
            case PacketHeartbeat:
                HandleHeartbeat(datagram, sender, now);
                break;
            case PacketData:
                HandleData(datagram, sender, now);
                break;
        }
    }

    private void HandleConnectRequest(ReadOnlySpan<byte> datagram, SocketAddress sender, long now)
    {
        if (!IsServer || datagram.Length < ConnectRequestSize)
        {
            return;
        }

        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(datagram.Slice(1, 4));
        uint token = BinaryPrimitives.ReadUInt32LittleEndian(datagram.Slice(5, 4));
        ulong clientSalt = BinaryPrimitives.ReadUInt64LittleEndian(datagram.Slice(9, 8));
        if (magic != ProtocolMagic || token != _connectToken || clientSalt == 0UL)
        {
            return;
        }

        // B4: Stateless challenge cookie — NEVER allocate a peer slot on ConnectRequest!
        long bucket = now / _cookieBucketTicks;
        ulong cookie = ComputeChallengeCookie(sender, bucket, clientSalt);
        SendConnectChallenge(cookie, clientSalt, sender);
    }

    private void HandleConnectChallenge(ReadOnlySpan<byte> datagram, SocketAddress sender, long now)
    {
        if (IsServer || _userDisconnected || _clientConnected || datagram.Length < ConnectChallengeSize)
        {
            return;
        }

        if (!SocketAddressesEqual(_peers[1].Address, sender))
        {
            return;
        }

        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(datagram.Slice(1, 4));
        ulong cookie = BinaryPrimitives.ReadUInt64LittleEndian(datagram.Slice(5, 8));
        ulong clientSalt = BinaryPrimitives.ReadUInt64LittleEndian(datagram.Slice(13, 8));
        if (magic != ProtocolMagic || clientSalt != _clientSalt)
        {
            return;
        }

        _challengeCookie = cookie;
        _challengeReceivedTicks = now;
        _handshakeState = ClientHandshakeState.SendingResponse;
        SendConnectResponse(now);
    }

    private void HandleConnectResponse(ReadOnlySpan<byte> datagram, SocketAddress sender, long now)
    {
        if (!IsServer || datagram.Length < ConnectResponseSize)
        {
            return;
        }

        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(datagram.Slice(1, 4));
        uint token = BinaryPrimitives.ReadUInt32LittleEndian(datagram.Slice(5, 4));
        ulong clientSalt = BinaryPrimitives.ReadUInt64LittleEndian(datagram.Slice(9, 8));
        ulong cookie = BinaryPrimitives.ReadUInt64LittleEndian(datagram.Slice(17, 8));
        if (magic != ProtocolMagic || token != _connectToken || clientSalt == 0UL)
        {
            return;
        }

        // B4: Verify stateless cookie against current or previous 10-second bucket.
        long bucket = now / _cookieBucketTicks;
        ulong expectedCurrent = ComputeChallengeCookie(sender, bucket, clientSalt);
        ulong expectedPrevious = ComputeChallengeCookie(sender, bucket - 1L, clientSalt);
        if (cookie != expectedCurrent && cookie != expectedPrevious)
        {
            return;
        }

        int existingSlot = FindPeerByAddress(sender);
        if (existingSlot > 0)
        {
            ref PeerSlot existing = ref _peers[existingSlot];
            if (existing.ClientSalt == clientSalt)
            {
                existing.LastReceivedTicks = now;
                SendConnectAccept(existing.ConnectionId, existing.ClientSalt, existing.ServerSalt, existing.SessionSalt, sender);
                return;
            }

            // Client timed out and reconnected with a fresh clientSalt from the same endpoint:
            // tear down the previous session and derive fresh per-session AEAD keys with a new serverSalt.
            ClearPeerSession(ref existing);
            _events.TryEnqueue(new NetTransportEvent(NetTransportEventKind.Disconnected, existing.ConnectionId, NetChannelKind.Control));
        }

        int freeSlot = existingSlot > 0 ? existingSlot : FindFreePeerSlot();
        if (freeSlot <= 0)
        {
            return;
        }

        ulong serverSalt = NextServerSalt();
        ulong sessionSalt = clientSalt ^ serverSalt;
        if (sessionSalt == 0UL)
        {
            sessionSalt = 1UL;
        }

        ref PeerSlot peer = ref _peers[freeSlot];
        peer.Active = true;
        peer.ClientSalt = clientSalt;
        peer.ServerSalt = serverSalt;
        peer.SessionSalt = sessionSalt;
        peer.SendCounter = 0UL;
        peer.MaxReceivedCounter = 0UL;
        peer.ReplayWindowMask = 0UL;
        peer.LastReceivedTicks = now;
        peer.LastSentTicks = now;
        CopySocketAddress(sender, peer.Address);

        if (_psk is not null)
        {
            DeriveSessionKeys(ref peer, clientSalt, serverSalt);
        }

        SendConnectAccept(peer.ConnectionId, clientSalt, serverSalt, peer.SessionSalt, peer.Address);
        _events.TryEnqueue(new NetTransportEvent(NetTransportEventKind.Connected, peer.ConnectionId, NetChannelKind.Control));
    }

    private void HandleConnectAccept(ReadOnlySpan<byte> datagram, SocketAddress sender, long now)
    {
        if (IsServer || _userDisconnected || _clientConnected)
        {
            return;
        }

        if (!SocketAddressesEqual(_peers[1].Address, sender))
        {
            return;
        }

        if (_psk is not null)
        {
            if (datagram.Length != AeadConnectAcceptSize)
            {
                _rejectedPacketCount++;
                return;
            }

            uint aeadMagic = BinaryPrimitives.ReadUInt32LittleEndian(datagram.Slice(1, 4));
            ulong aeadSessionSalt = BinaryPrimitives.ReadUInt64LittleEndian(datagram.Slice(9, 8));
            ulong serverSalt = BinaryPrimitives.ReadUInt64LittleEndian(datagram.Slice(17, 8));
            if (aeadMagic != ProtocolMagic || aeadSessionSalt == 0UL || serverSalt == 0UL)
            {
                _rejectedPacketCount++;
                return;
            }

            ulong expectedSessionSalt = _clientSalt ^ serverSalt;
            if (expectedSessionSalt == 0UL)
            {
                expectedSessionSalt = 1UL;
            }

            if (aeadSessionSalt != expectedSessionSalt)
            {
                _rejectedPacketCount++;
                return;
            }

            Span<byte> expectedMac = stackalloc byte[ConnectAcceptMacSize];
            ComputeConnectAcceptMac(_psk, datagram.Slice(0, 25), _clientSalt, expectedMac);
            if (!CryptographicOperations.FixedTimeEquals(expectedMac, datagram.Slice(25, ConnectAcceptMacSize)))
            {
                _rejectedPacketCount++;
                return;
            }

            ref PeerSlot clientPeer = ref _peers[1];
            clientPeer.LastReceivedTicks = now;
            clientPeer.ClientSalt = _clientSalt;
            clientPeer.ServerSalt = serverSalt;
            clientPeer.SessionSalt = aeadSessionSalt;
            clientPeer.Active = true;
            DeriveSessionKeys(ref clientPeer, _clientSalt, serverSalt);

            _clientConnected = true;
            _handshakeState = ClientHandshakeState.Connected;
            _events.TryEnqueue(new NetTransportEvent(NetTransportEventKind.Connected, clientPeer.ConnectionId, NetChannelKind.Control));
            return;
        }

        if (datagram.Length < ConnectAcceptSize)
        {
            return;
        }

        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(datagram.Slice(1, 4));
        ulong sessionSalt = BinaryPrimitives.ReadUInt64LittleEndian(datagram.Slice(9, 8));
        if (magic != ProtocolMagic || sessionSalt == 0UL)
        {
            return;
        }

        _peers[1].LastReceivedTicks = now;
        _peers[1].SessionSalt = sessionSalt;
        _clientConnected = true;
        _handshakeState = ClientHandshakeState.Connected;
        _peers[1].Active = true;
        _peers[1].SendCounter = 0UL;
        _peers[1].MaxReceivedCounter = 0UL;
        _peers[1].ReplayWindowMask = 0UL;
        _events.TryEnqueue(new NetTransportEvent(NetTransportEventKind.Connected, _peers[1].ConnectionId, NetChannelKind.Control));
    }

    private void HandleDisconnect(ReadOnlySpan<byte> datagram, SocketAddress sender)
    {
        int slot = FindPeerByAddress(sender);
        if (slot <= 0)
        {
            return;
        }

        ref PeerSlot peer = ref _peers[slot];
        if (!TryAuthenticateControlPacket(datagram, ref peer))
        {
            return;
        }

        ClearPeerSession(ref peer);
        if (!IsServer)
        {
            _clientConnected = false;
            _userDisconnected = true;
        }

        _events.TryEnqueue(new NetTransportEvent(NetTransportEventKind.Disconnected, peer.ConnectionId, NetChannelKind.Control));
    }

    private void HandleHeartbeat(ReadOnlySpan<byte> datagram, SocketAddress sender, long now)
    {
        int slot = FindPeerByAddress(sender);
        if (slot <= 0)
        {
            return;
        }

        ref PeerSlot peer = ref _peers[slot];
        if (TryAuthenticateControlPacket(datagram, ref peer))
        {
            peer.LastReceivedTicks = now;
        }
    }

    private void HandleData(ReadOnlySpan<byte> datagram, SocketAddress sender, long now)
    {
        if (_psk is not null)
        {
            if (datagram.Length < AeadDataHeaderSize + AeadTagSize)
            {
                _rejectedPacketCount++;
                return;
            }

            ulong aeadSalt = BinaryPrimitives.ReadUInt64LittleEndian(datagram.Slice(2, 8));
            ulong counter = BinaryPrimitives.ReadUInt64LittleEndian(datagram.Slice(10, 8));
            if (aeadSalt == 0UL || counter == 0UL)
            {
                _rejectedPacketCount++;
                return;
            }

            int aeadSlot = FindPeerByAddress(sender);
            if (aeadSlot <= 0)
            {
                return;
            }

            ref PeerSlot aeadPeer = ref _peers[aeadSlot];
            ChaCha20Poly1305? recvAead = aeadPeer.RecvAead;
            if (aeadPeer.SessionSalt != aeadSalt || recvAead is null)
            {
                _rejectedPacketCount++;
                return;
            }

            if (IsCounterReplay(counter, aeadPeer.MaxReceivedCounter, aeadPeer.ReplayWindowMask))
            {
                _rejectedPacketCount++;
                return;
            }

            int encryptedLength = datagram.Length - AeadDataHeaderSize - AeadTagSize;
            if (encryptedLength > _pool.BufferSize)
            {
                return;
            }

            if (!_pool.TryRent(out PacketBuffer decryptedBuffer))
            {
                return;
            }

            Span<byte> nonce = stackalloc byte[AeadNonceSize];
            WriteNonce(nonce, counter);

            ReadOnlySpan<byte> aad = datagram.Slice(0, AeadDataHeaderSize);
            ReadOnlySpan<byte> ciphertext = datagram.Slice(AeadDataHeaderSize, encryptedLength);
            ReadOnlySpan<byte> tag = datagram.Slice(AeadDataHeaderSize + encryptedLength, AeadTagSize);
            Span<byte> plaintext = decryptedBuffer.BufferSpan.Slice(0, encryptedLength);

            try
            {
                recvAead.Decrypt(nonce, ciphertext, tag, plaintext, aad);
            }
            catch (CryptographicException)
            {
                decryptedBuffer.Release();
                _rejectedPacketCount++;
                return;
            }

            RecordCounter(counter, ref aeadPeer.MaxReceivedCounter, ref aeadPeer.ReplayWindowMask);
            aeadPeer.LastReceivedTicks = now;

            decryptedBuffer = decryptedBuffer.WithLength(encryptedLength);
            var aeadChannel = (NetChannelKind)datagram[1];
            if (!_events.TryEnqueue(new NetTransportEvent(NetTransportEventKind.Data, aeadPeer.ConnectionId, aeadChannel, decryptedBuffer)))
            {
                decryptedBuffer.Release();
            }

            return;
        }

        if (datagram.Length < DataHeaderSize)
        {
            return;
        }

        ulong sessionSalt = BinaryPrimitives.ReadUInt64LittleEndian(datagram.Slice(2, 8));
        if (sessionSalt == 0UL)
        {
            return;
        }

        int slot = FindPeerByAddress(sender);
        if (slot <= 0)
        {
            return;
        }

        ref PeerSlot peer = ref _peers[slot];
        if (peer.SessionSalt != sessionSalt)
        {
            return;
        }

        peer.LastReceivedTicks = now;

        int payloadLength = datagram.Length - DataHeaderSize;
        if (payloadLength > _pool.BufferSize)
        {
            return;
        }

        if (!_pool.TryRent(out PacketBuffer buffer))
        {
            return;
        }

        datagram.Slice(DataHeaderSize).CopyTo(buffer.BufferSpan);
        buffer = buffer.WithLength(payloadLength);
        var channel = (NetChannelKind)datagram[1];
        if (!_events.TryEnqueue(new NetTransportEvent(NetTransportEventKind.Data, peer.ConnectionId, channel, buffer)))
        {
            buffer.Release();
        }
    }

    private void SendConnectRequest(long now)
    {
        Span<byte> buf = _sendBuffer.AsSpan(0, ConnectRequestSize);
        buf[0] = PacketConnectRequest;
        BinaryPrimitives.WriteUInt32LittleEndian(buf.Slice(1, 4), ProtocolMagic);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.Slice(5, 4), _connectToken);
        BinaryPrimitives.WriteUInt64LittleEndian(buf.Slice(9, 8), _clientSalt);
        TrySendRaw(buf, _peers[1].Address);
        _lastConnectSendTicks = now;
    }

    private void SendConnectChallenge(ulong cookie, ulong clientSalt, SocketAddress target)
    {
        Span<byte> buf = _sendBuffer.AsSpan(0, ConnectChallengeSize);
        buf[0] = PacketConnectChallenge;
        BinaryPrimitives.WriteUInt32LittleEndian(buf.Slice(1, 4), ProtocolMagic);
        BinaryPrimitives.WriteUInt64LittleEndian(buf.Slice(5, 8), cookie);
        BinaryPrimitives.WriteUInt64LittleEndian(buf.Slice(13, 8), clientSalt);
        TrySendRaw(buf, target);
    }

    private void SendConnectResponse(long now)
    {
        Span<byte> buf = _sendBuffer.AsSpan(0, ConnectResponseSize);
        buf[0] = PacketConnectResponse;
        BinaryPrimitives.WriteUInt32LittleEndian(buf.Slice(1, 4), ProtocolMagic);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.Slice(5, 4), _connectToken);
        BinaryPrimitives.WriteUInt64LittleEndian(buf.Slice(9, 8), _clientSalt);
        BinaryPrimitives.WriteUInt64LittleEndian(buf.Slice(17, 8), _challengeCookie);
        TrySendRaw(buf, _peers[1].Address);
        _lastConnectSendTicks = now;
    }

    private void SendConnectAccept(NetConnectionId assignedId, ulong clientSalt, ulong serverSalt, ulong sessionSalt, SocketAddress target)
    {
        if (_psk is not null)
        {
            Span<byte> aeadBuf = _sendBuffer.AsSpan(0, AeadConnectAcceptSize);
            aeadBuf[0] = PacketConnectAccept;
            BinaryPrimitives.WriteUInt32LittleEndian(aeadBuf.Slice(1, 4), ProtocolMagic);
            BinaryPrimitives.WriteUInt32LittleEndian(aeadBuf.Slice(5, 4), assignedId.Value);
            BinaryPrimitives.WriteUInt64LittleEndian(aeadBuf.Slice(9, 8), sessionSalt);
            BinaryPrimitives.WriteUInt64LittleEndian(aeadBuf.Slice(17, 8), serverSalt);
            ComputeConnectAcceptMac(_psk, aeadBuf.Slice(0, 25), clientSalt, aeadBuf.Slice(25, ConnectAcceptMacSize));
            TrySendRaw(aeadBuf, target);
            return;
        }

        Span<byte> buf = _sendBuffer.AsSpan(0, ConnectAcceptSize);
        buf[0] = PacketConnectAccept;
        BinaryPrimitives.WriteUInt32LittleEndian(buf.Slice(1, 4), ProtocolMagic);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.Slice(5, 4), assignedId.Value);
        BinaryPrimitives.WriteUInt64LittleEndian(buf.Slice(9, 8), sessionSalt);
        TrySendRaw(buf, target);
    }

    private void SendControlPacket(byte packetType, ref PeerSlot peer)
    {
        if (_psk is not null)
        {
            ChaCha20Poly1305? sendAead = peer.SendAead;
            if (sendAead is null)
            {
                return;
            }

            ulong counter = ++peer.SendCounter;
            Span<byte> aad = _sendBuffer.AsSpan(0, AeadControlHeaderSize);
            aad[0] = packetType;
            BinaryPrimitives.WriteUInt64LittleEndian(aad.Slice(1, 8), peer.SessionSalt);
            BinaryPrimitives.WriteUInt64LittleEndian(aad.Slice(9, 8), counter);

            Span<byte> plaintext = stackalloc byte[AeadControlPlaintextSize];
            BinaryPrimitives.WriteUInt32LittleEndian(plaintext.Slice(0, 4), ProtocolMagic);
            BinaryPrimitives.WriteUInt32LittleEndian(plaintext.Slice(4, 4), peer.ConnectionId.Value);

            Span<byte> nonce = stackalloc byte[AeadNonceSize];
            WriteNonce(nonce, counter);

            Span<byte> ciphertext = _sendBuffer.AsSpan(AeadControlHeaderSize, AeadControlPlaintextSize);
            Span<byte> tag = _sendBuffer.AsSpan(AeadControlHeaderSize + AeadControlPlaintextSize, AeadTagSize);
            sendAead.Encrypt(nonce, plaintext, ciphertext, tag, aad);
            TrySendRaw(_sendBuffer.AsSpan(0, AeadControlPacketSize), peer.Address);
            return;
        }

        Span<byte> buf = _sendBuffer.AsSpan(0, ControlSize);
        buf[0] = packetType;
        BinaryPrimitives.WriteUInt32LittleEndian(buf.Slice(1, 4), ProtocolMagic);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.Slice(5, 4), peer.ConnectionId.Value);
        BinaryPrimitives.WriteUInt64LittleEndian(buf.Slice(9, 8), peer.SessionSalt);
        TrySendRaw(buf, peer.Address);
    }

    private bool TryAuthenticateControlPacket(ReadOnlySpan<byte> datagram, ref PeerSlot peer)
    {
        if (_psk is not null)
        {
            ChaCha20Poly1305? recvAead = peer.RecvAead;
            if (recvAead is null || datagram.Length != AeadControlPacketSize)
            {
                _rejectedPacketCount++;
                return false;
            }

            ulong sessionSalt = BinaryPrimitives.ReadUInt64LittleEndian(datagram.Slice(1, 8));
            ulong counter = BinaryPrimitives.ReadUInt64LittleEndian(datagram.Slice(9, 8));
            if (sessionSalt == 0UL || counter == 0UL || peer.SessionSalt != sessionSalt)
            {
                _rejectedPacketCount++;
                return false;
            }

            if (IsCounterReplay(counter, peer.MaxReceivedCounter, peer.ReplayWindowMask))
            {
                _rejectedPacketCount++;
                return false;
            }

            Span<byte> nonce = stackalloc byte[AeadNonceSize];
            WriteNonce(nonce, counter);

            ReadOnlySpan<byte> aad = datagram.Slice(0, AeadControlHeaderSize);
            ReadOnlySpan<byte> ciphertext = datagram.Slice(AeadControlHeaderSize, AeadControlPlaintextSize);
            ReadOnlySpan<byte> tag = datagram.Slice(AeadControlHeaderSize + AeadControlPlaintextSize, AeadTagSize);
            Span<byte> plaintext = stackalloc byte[AeadControlPlaintextSize];

            try
            {
                recvAead.Decrypt(nonce, ciphertext, tag, plaintext, aad);
            }
            catch (CryptographicException)
            {
                _rejectedPacketCount++;
                return false;
            }

            uint magic = BinaryPrimitives.ReadUInt32LittleEndian(plaintext.Slice(0, 4));
            if (magic != ProtocolMagic)
            {
                _rejectedPacketCount++;
                return false;
            }

            RecordCounter(counter, ref peer.MaxReceivedCounter, ref peer.ReplayWindowMask);
            return true;
        }

        if (datagram.Length < ControlSize)
        {
            return false;
        }

        uint plainMagic = BinaryPrimitives.ReadUInt32LittleEndian(datagram.Slice(1, 4));
        ulong plainSalt = BinaryPrimitives.ReadUInt64LittleEndian(datagram.Slice(9, 8));
        return plainMagic == ProtocolMagic && plainSalt != 0UL && peer.SessionSalt == plainSalt;
    }

    private void DeriveSessionKeys(ref PeerSlot peer, ulong clientSalt, ulong serverSalt)
    {
        DisposePeerAead(ref peer);

        Span<byte> salt = stackalloc byte[16];
        BinaryPrimitives.WriteUInt64LittleEndian(salt.Slice(0, 8), clientSalt);
        BinaryPrimitives.WriteUInt64LittleEndian(salt.Slice(8, 8), serverSalt);

        Span<byte> c2sKey = stackalloc byte[EncryptionKeySize];
        Span<byte> s2cKey = stackalloc byte[EncryptionKeySize];
        try
        {
            HKDF.DeriveKey(HashAlgorithmName.SHA256, _psk!, c2sKey, salt, "aibou-udp-c2s"u8);
            HKDF.DeriveKey(HashAlgorithmName.SHA256, _psk!, s2cKey, salt, "aibou-udp-s2c"u8);

            if (IsServer)
            {
                peer.SendAead = new ChaCha20Poly1305(s2cKey);
                peer.RecvAead = new ChaCha20Poly1305(c2sKey);
            }
            else
            {
                peer.SendAead = new ChaCha20Poly1305(c2sKey);
                peer.RecvAead = new ChaCha20Poly1305(s2cKey);
            }

            peer.SendCounter = 0UL;
            peer.MaxReceivedCounter = 0UL;
            peer.ReplayWindowMask = 0UL;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(c2sKey);
            CryptographicOperations.ZeroMemory(s2cKey);
        }
    }

    private static void ClearPeerSession(ref PeerSlot peer)
    {
        peer.Active = false;
        peer.ClientSalt = 0UL;
        peer.ServerSalt = 0UL;
        peer.SessionSalt = 0UL;
        peer.SendCounter = 0UL;
        peer.MaxReceivedCounter = 0UL;
        peer.ReplayWindowMask = 0UL;
        DisposePeerAead(ref peer);
    }

    private static void DisposePeerAead(ref PeerSlot peer)
    {
        peer.SendAead?.Dispose();
        peer.SendAead = null;
        peer.RecvAead?.Dispose();
        peer.RecvAead = null;
    }

    private static ulong GenerateFreshClientSalt()
    {
        Span<byte> bytes = stackalloc byte[8];
        RandomNumberGenerator.Fill(bytes);
        return BinaryPrimitives.ReadUInt64LittleEndian(bytes) | 1UL;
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

    private static void WriteNonce(Span<byte> nonce, ulong counter)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(nonce.Slice(0, 4), 0u);
        BinaryPrimitives.WriteUInt64LittleEndian(nonce.Slice(4, 8), counter);
    }

    private static bool IsCounterReplay(ulong counter, ulong maxReceived, ulong windowMask)
    {
        if (counter > maxReceived)
        {
            return false;
        }

        ulong diff = maxReceived - counter;
        if (diff >= 64UL)
        {
            return true;
        }

        return (windowMask & (1UL << (int)diff)) != 0UL;
    }

    private static void RecordCounter(ulong counter, ref ulong maxReceived, ref ulong windowMask)
    {
        if (counter > maxReceived)
        {
            ulong shift = counter - maxReceived;
            windowMask = shift >= 64UL ? 1UL : ((windowMask << (int)shift) | 1UL);
            maxReceived = counter;
        }
        else
        {
            windowMask |= 1UL << (int)(maxReceived - counter);
        }
    }

    private ulong ComputeChallengeCookie(SocketAddress remoteAddress, long timeBucket, ulong clientSalt)
    {
        ulong v0 = 0x736f6d6570736575UL ^ _serverSecret0;
        ulong v1 = 0x646f72616e646f6dUL ^ _serverSecret1;
        ulong v2 = 0x6c7967656e657261UL ^ _serverSecret0;
        ulong v3 = 0x7465646279746573UL ^ _serverSecret1;

        SipAbsorb(ref v0, ref v1, ref v2, ref v3, unchecked((ulong)timeBucket));
        SipAbsorb(ref v0, ref v1, ref v2, ref v3, clientSalt);

        ReadOnlySpan<byte> addrBytes = remoteAddress.Buffer.Span.Slice(0, remoteAddress.Size);
        int offset = 0;
        while (offset + 8 <= addrBytes.Length)
        {
            ulong m = BinaryPrimitives.ReadUInt64LittleEndian(addrBytes.Slice(offset, 8));
            SipAbsorb(ref v0, ref v1, ref v2, ref v3, m);
            offset += 8;
        }

        ulong tail = ((ulong)addrBytes.Length) << 56;
        int rem = addrBytes.Length - offset;
        for (int i = 0; i < rem; i++)
        {
            tail |= ((ulong)addrBytes[offset + i]) << (i * 8);
        }

        SipAbsorb(ref v0, ref v1, ref v2, ref v3, tail);

        v2 ^= 0xffUL;
        SipRound(ref v0, ref v1, ref v2, ref v3);
        SipRound(ref v0, ref v1, ref v2, ref v3);
        SipRound(ref v0, ref v1, ref v2, ref v3);
        SipRound(ref v0, ref v1, ref v2, ref v3);

        return v0 ^ v1 ^ v2 ^ v3;
    }

    private static void SipAbsorb(ref ulong v0, ref ulong v1, ref ulong v2, ref ulong v3, ulong m)
    {
        v3 ^= m;
        SipRound(ref v0, ref v1, ref v2, ref v3);
        SipRound(ref v0, ref v1, ref v2, ref v3);
        v0 ^= m;
    }

    private static void SipRound(ref ulong v0, ref ulong v1, ref ulong v2, ref ulong v3)
    {
        v0 += v1;
        v1 = BitOperations.RotateLeft(v1, 13);
        v1 ^= v0;
        v0 = BitOperations.RotateLeft(v0, 32);
        v2 += v3;
        v3 = BitOperations.RotateLeft(v3, 16);
        v3 ^= v2;
        v0 += v3;
        v3 = BitOperations.RotateLeft(v3, 21);
        v3 ^= v0;
        v2 += v1;
        v1 = BitOperations.RotateLeft(v1, 17);
        v1 ^= v2;
        v2 = BitOperations.RotateLeft(v2, 32);
    }

    private ulong NextServerSalt()
    {
        ulong z = _saltRngState += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return (z ^ (z >> 31)) | 1UL;
    }

    private bool TrySendRaw(ReadOnlySpan<byte> data, SocketAddress target)
    {
        try
        {
            return _socket.SendTo(data, SocketFlags.None, target) == data.Length;
        }
        catch (SocketException)
        {
            return false;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    private int FindPeerByAddress(SocketAddress address)
    {
        for (int i = 1; i < _peers.Length; i++)
        {
            if (_peers[i].Active && SocketAddressesEqual(_peers[i].Address, address))
            {
                return i;
            }
        }

        return 0;
    }

    private int FindFreePeerSlot()
    {
        for (int i = 1; i < _peers.Length; i++)
        {
            if (!_peers[i].Active)
            {
                return i;
            }
        }

        return 0;
    }

    private static bool SocketAddressesEqual(SocketAddress a, SocketAddress b)
    {
        if (a.Size != b.Size)
        {
            return false;
        }

        return a.Buffer.Span.Slice(0, a.Size).SequenceEqual(b.Buffer.Span.Slice(0, b.Size));
    }

    private static void CopySocketAddress(SocketAddress source, SocketAddress destination)
    {
        source.Buffer.Span.Slice(0, source.Size).CopyTo(destination.Buffer.Span);
        destination.Size = source.Size;
    }

    private static Socket CreateUdpSocket(IPAddress bindAddress, int port)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            // B3: Disable ICMP port-unreachable connection-reset errors on desktop sockets where supported.
            const int udpConnResetIoctl = -1744830452;
            try
            {
                socket.IOControl(udpConnResetIoctl, new byte[4], null);
            }
            catch (PlatformNotSupportedException)
            {
            }
            catch (SocketException)
            {
            }

            socket.Blocking = false;
            socket.Bind(new IPEndPoint(bindAddress, port));
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static void ThrowIfBrowser()
    {
        if (OperatingSystem.IsBrowser())
        {
            throw new PlatformNotSupportedException("UdpNetTransport is not supported on browser-wasm.");
        }
    }
}
