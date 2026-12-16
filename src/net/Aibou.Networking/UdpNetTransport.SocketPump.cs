using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace Aibou.Networking;

public sealed partial class UdpNetTransport
{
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

}
