using System.Buffers.Binary;
using System.Globalization;

namespace Aibou.Networking;

/// <summary>
/// Implements bounded snapshot transfer, deterministic backup election, state restore, and a three-second re-signal/reconnect window for listen-server migration.
/// </summary>
public sealed class HostMigrationCoordinator
{
    private const uint SnapshotMagic = 0x4247494D;
    private const byte SnapshotVersion = 1;
    private const int HeaderSize = 25;
    private const int ChunkPayloadSize = PacketBufferPool.SafePayloadBudget - HeaderSize;
    private const int MaxSnapshotBytesAllowed = ChunkPayloadSize * ushort.MaxValue;
    private static readonly TimeSpan ReconnectTimeout = TimeSpan.FromSeconds(3);
    private readonly IHostMigrationProvider _provider;
    private readonly string _localPeerId;
    private readonly string _hostPeerId;
    private readonly byte[] _snapshotBuffer;
    private readonly int _maxSnapshotBytes;
    private byte[]? _lastSnapshot;
    private DateTimeOffset _lastSnapshotAtUtc;
    private DateTimeOffset _lastSnapshotReceivedAtUtc;
    private uint _lastSnapshotSequence;
    private uint _snapshotSequence;
    private uint _receivingSequence;
    private int _receivingTotalLength;
    private int _receivingTotalChunks;
    private int _receivingNextChunk;
    private byte[]? _receivingBuffer;
    private DateTimeOffset _receivingCapturedAtUtc;

    /// <summary>Creates a migration coordinator for one session peer.</summary>
    public HostMigrationCoordinator(
        IHostMigrationProvider provider,
        string localPeerId,
        string hostPeerId,
        TimeSpan snapshotInterval,
        int maxSnapshotBytes = 1_048_576)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(localPeerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(hostPeerId);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(snapshotInterval, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxSnapshotBytes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxSnapshotBytes, MaxSnapshotBytesAllowed);
        _provider = provider;
        _localPeerId = localPeerId;
        _hostPeerId = hostPeerId;
        SnapshotInterval = snapshotInterval;
        _maxSnapshotBytes = maxSnapshotBytes;
        _snapshotBuffer = new byte[maxSnapshotBytes];
    }

    /// <summary>Gets the maximum expected time between snapshots sent to the designated backup peer.</summary>
    public TimeSpan SnapshotInterval { get; }

    /// <summary>Writes the latest migration blob to the designated backup using reliable, bounded DataChannel chunks.</summary>
    public bool TrySendSnapshot(INetTransport transport, NetConnectionId backupConnection, DateTimeOffset capturedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(transport);
        int length = _provider.WriteMigrationSnapshot(_snapshotBuffer);
        if (length <= 0 || length > _maxSnapshotBytes)
        {
            return false;
        }

        int chunkCount = checked((length + ChunkPayloadSize - 1) / ChunkPayloadSize);
        uint sequence = unchecked(++_snapshotSequence);
        if (sequence == 0)
        {
            sequence = unchecked(++_snapshotSequence);
        }

        Span<byte> packet = stackalloc byte[PacketBufferPool.SafePayloadBudget];
        for (int chunk = 0; chunk < chunkCount; chunk++)
        {
            int offset = chunk * ChunkPayloadSize;
            int chunkLength = Math.Min(ChunkPayloadSize, length - offset);
            BinaryPrimitives.WriteUInt32LittleEndian(packet, SnapshotMagic);
            packet[4] = SnapshotVersion;
            BinaryPrimitives.WriteUInt32LittleEndian(packet[5..], sequence);
            BinaryPrimitives.WriteInt32LittleEndian(packet[9..], length);
            BinaryPrimitives.WriteUInt16LittleEndian(packet[13..], checked((ushort)chunk));
            BinaryPrimitives.WriteUInt16LittleEndian(packet[15..], checked((ushort)chunkCount));
            BinaryPrimitives.WriteInt64LittleEndian(packet[17..], capturedAtUtc.UtcTicks);
            _snapshotBuffer.AsSpan(offset, chunkLength).CopyTo(packet[HeaderSize..]);
            if (!transport.TrySend(backupConnection, NetChannelKind.ReliableOrdered, packet[..(HeaderSize + chunkLength)]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Accepts one reliable snapshot fragment. Returns true only when the complete migration blob has been stored.</summary>
    public bool TryAcceptSnapshot(NetChannelKind channel, string senderPeerId, ReadOnlySpan<byte> packet, DateTimeOffset receivedAtUtc)
    {
        if (channel != NetChannelKind.ReliableOrdered ||
            !string.Equals(senderPeerId, _hostPeerId, StringComparison.Ordinal) ||
            packet.Length < HeaderSize ||
            packet.Length > PacketBufferPool.SafePayloadBudget ||
            BinaryPrimitives.ReadUInt32LittleEndian(packet) != SnapshotMagic ||
            packet[4] != SnapshotVersion)
        {
            return false;
        }

        uint sequence = BinaryPrimitives.ReadUInt32LittleEndian(packet[5..]);
        int totalLength = BinaryPrimitives.ReadInt32LittleEndian(packet[9..]);
        int chunkIndex = BinaryPrimitives.ReadUInt16LittleEndian(packet[13..]);
        int chunkCount = BinaryPrimitives.ReadUInt16LittleEndian(packet[15..]);
        int expectedChunks = totalLength > 0 ? (int)(((long)totalLength + ChunkPayloadSize - 1) / ChunkPayloadSize) : 0;
        long capturedAtTicks = BinaryPrimitives.ReadInt64LittleEndian(packet[17..]);
        if (sequence == 0 || totalLength <= 0 || totalLength > _maxSnapshotBytes || chunkCount != expectedChunks ||
            chunkIndex >= chunkCount ||
            capturedAtTicks < DateTime.MinValue.Ticks ||
            capturedAtTicks > DateTime.MaxValue.Ticks ||
            (chunkIndex == 0 && _lastSnapshot is not null && !IsSequenceNewer(sequence, _lastSnapshotSequence)) ||
            (chunkIndex != 0 && sequence == _receivingSequence && _receivingTotalLength != totalLength))
        {
            ResetIfReceivingSequence(sequence);
            return false;
        }

        DateTimeOffset capturedAtUtc = new(capturedAtTicks, TimeSpan.Zero);

        if (chunkIndex == 0)
        {
            if (_receivingBuffer is not null &&
                sequence != _receivingSequence &&
                !IsSequenceNewer(sequence, _receivingSequence))
            {
                return false;
            }

            _receivingBuffer = new byte[totalLength];
            _receivingSequence = sequence;
            _receivingTotalLength = totalLength;
            _receivingTotalChunks = chunkCount;
            _receivingNextChunk = 0;
            _receivingCapturedAtUtc = capturedAtUtc;
        }

        if (_receivingBuffer is null || _receivingSequence != sequence || _receivingTotalChunks != chunkCount ||
            _receivingCapturedAtUtc != capturedAtUtc || chunkIndex != _receivingNextChunk)
        {
            ResetIfReceivingSequence(sequence);
            return false;
        }

        int offset = chunkIndex * ChunkPayloadSize;
        int expectedLength = Math.Min(ChunkPayloadSize, totalLength - offset);
        ReadOnlySpan<byte> payload = packet[HeaderSize..];
        if (payload.Length != expectedLength)
        {
            ResetReceiveState();
            return false;
        }

        payload.CopyTo(_receivingBuffer.AsSpan(offset, expectedLength));
        _receivingNextChunk++;
        if (_receivingNextChunk != _receivingTotalChunks)
        {
            return false;
        }

        _lastSnapshot = _receivingBuffer;
        _lastSnapshotAtUtc = _receivingCapturedAtUtc;
        _lastSnapshotReceivedAtUtc = receivedAtUtc;
        _lastSnapshotSequence = _receivingSequence;
        ResetReceiveState();
        return true;
    }

    /// <summary>Promotes the lexicographically lowest live backup, restores its last snapshot, and invokes the re-signal/reconnect callback under a three-second deadline.</summary>
    public async ValueTask<HostMigrationResult> TryPromoteAsync(
        ReadOnlyMemory<string> activePeerIds,
        DateTimeOffset hostLostAtUtc,
        ISignalingClient signaling,
        Func<string, CancellationToken, ValueTask<bool>> reSignalAndReconnect,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(signaling);
        ArgumentNullException.ThrowIfNull(reSignalAndReconnect);
        if (!_provider.CanPromoteToHost || _lastSnapshot is null)
        {
            return Failure("The peer has no valid migration snapshot.");
        }

        if (activePeerIds.IsEmpty)
        {
            return Failure("No live peers remain for deterministic host election.");
        }

        ReadOnlySpan<string> peers = activePeerIds.Span;
        string electedPeer = peers[0];
        for (int i = 1; i < peers.Length; i++)
        {
            if (string.CompareOrdinal(peers[i], electedPeer) < 0)
            {
                electedPeer = peers[i];
            }
        }

        string policyChoice = _provider.SelectBackupHost(peers);
        if (!string.Equals(policyChoice, electedPeer, StringComparison.Ordinal) ||
            !string.Equals(electedPeer, _localPeerId, StringComparison.Ordinal))
        {
            return Failure("This peer was not selected by the deterministic backup election.");
        }

        TimeSpan snapshotAge = hostLostAtUtc - _lastSnapshotReceivedAtUtc;
        if (snapshotAge < TimeSpan.Zero || snapshotAge > SnapshotInterval)
        {
            return new HostMigrationResult(false, null, snapshotAge, "The backup snapshot is older than one configured blob interval.");
        }

        if (!signaling.IsConnected || !string.Equals(signaling.LocalPeerId, _localPeerId, StringComparison.Ordinal))
        {
            return new HostMigrationResult(false, null, snapshotAge, "The promoted peer cannot re-signal through the active rendezvous session.");
        }

        if (!_provider.TryRestoreMigrationSnapshot(_lastSnapshot))
        {
            return new HostMigrationResult(false, null, snapshotAge, "The host migration snapshot could not be restored.");
        }

        string payload = string.Concat(
            _localPeerId,
            "|",
            _lastSnapshotSequence.ToString(CultureInfo.InvariantCulture),
            "|",
            _lastSnapshotAtUtc.ToString("O", CultureInfo.InvariantCulture));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ReconnectTimeout);
        try
        {
            await signaling.SendAsync(
                    new SignalingMessage(SignalingMessageKind.HostMigration, _localPeerId, string.Empty, payload),
                    timeout.Token)
                .AsTask()
                .WaitAsync(timeout.Token)
                .ConfigureAwait(false);
            bool reconnected = await reSignalAndReconnect(_localPeerId, timeout.Token).AsTask().WaitAsync(timeout.Token).ConfigureAwait(false);
            return reconnected
                ? new HostMigrationResult(true, _localPeerId, snapshotAge, null)
                : new HostMigrationResult(false, null, snapshotAge, "The peers did not reconnect to the promoted listen server.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new HostMigrationResult(false, null, snapshotAge, "Host migration exceeded the three-second reconnect deadline.");
        }
    }

    private static HostMigrationResult Failure(string reason) => new(false, null, TimeSpan.Zero, reason);

    private static bool IsSequenceNewer(uint candidate, uint baseline) =>
        unchecked((int)(candidate - baseline)) > 0;

    private void ResetIfReceivingSequence(uint sequence)
    {
        if (_receivingBuffer is not null && sequence == _receivingSequence)
        {
            ResetReceiveState();
        }
    }

    private void ResetReceiveState()
    {
        _receivingBuffer = null;
        _receivingSequence = 0;
        _receivingTotalLength = 0;
        _receivingTotalChunks = 0;
        _receivingNextChunk = 0;
        _receivingCapturedAtUtc = default;
    }
}
