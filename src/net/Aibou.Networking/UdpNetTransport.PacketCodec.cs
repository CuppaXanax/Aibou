using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;

namespace Aibou.Networking;

public sealed partial class UdpNetTransport
{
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
            if (encryptedLength > _pool.BufferSize || !_pool.TryRent(out PacketBuffer decryptedBuffer))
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
        if (payloadLength > _pool.BufferSize || !_pool.TryRent(out PacketBuffer buffer))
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
}
