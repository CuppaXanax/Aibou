using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Security.Cryptography;

namespace Aibou.Networking;

public sealed partial class UdpNetTransport
{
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
}
