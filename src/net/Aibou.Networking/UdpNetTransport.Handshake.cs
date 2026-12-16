using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace Aibou.Networking;

public sealed partial class UdpNetTransport
{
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
}
