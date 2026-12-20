using System.Buffers.Binary;
using System.Diagnostics;
using Aibou.Networking;
using Xunit;

namespace Aibou.UnitTests;

public sealed class HostMigrationCoordinatorTests
{
    [Fact]
    public async Task HostMigrationCoordinator_TransfersFragmentedBlobRestoresAndReconnectsWithinWindow()
    {
        DateTimeOffset capturedAt = DateTimeOffset.UtcNow;
        var hostProvider = new TestMigrationProvider(Enumerable.Range(0, 3_000).Select(value => (byte)value).ToArray());
        var backupProvider = new TestMigrationProvider([]);
        var host = new HostMigrationCoordinator(hostProvider, "peer-host", "peer-host", TimeSpan.FromSeconds(2));
        var backup = new HostMigrationCoordinator(backupProvider, "peer-backup", "peer-host", TimeSpan.FromSeconds(2));
        using var wire = new CapturingTransport();

        Assert.True(host.TrySendSnapshot(wire, new NetConnectionId(1), capturedAt));
        Assert.True(wire.Packets.Count > 1);
        bool completed = false;
        foreach (byte[] packet in wire.Packets)
        {
            completed = backup.TryAcceptSnapshot(NetChannelKind.ReliableOrdered, "peer-host", packet, capturedAt.AddMilliseconds(10));
        }

        Assert.True(completed);
        using var signaling = new TestSignalingClient("peer-backup");
        var reconnectTimer = Stopwatch.StartNew();
        HostMigrationResult result = await backup.TryPromoteAsync(
            new[] { "peer-other", "peer-backup" },
            capturedAt.AddSeconds(1),
            signaling,
            (peerId, _) =>
            {
                Assert.Equal("peer-backup", peerId);
                return ValueTask.FromResult(true);
            });

        Assert.True(result.Succeeded);
        Assert.Equal("peer-backup", result.NewHostPeerId);
        Assert.Equal(TimeSpan.FromMilliseconds(990), result.SnapshotAge);
        Assert.True(reconnectTimer.Elapsed < TimeSpan.FromSeconds(3));
        Assert.Equal(hostProvider.State, backupProvider.RestoredState);
        Assert.Single(signaling.SentMessages);
        Assert.Equal(SignalingMessageKind.HostMigration, signaling.SentMessages[0].Kind);
    }

    [Fact]
    public async Task HostMigrationCoordinator_RejectsStaleSnapshotsAndNonElectedBackup()
    {
        DateTimeOffset capturedAt = DateTimeOffset.UtcNow;
        var provider = new TestMigrationProvider([1, 2, 3]);
        var coordinator = new HostMigrationCoordinator(provider, "peer-z", "peer-host", TimeSpan.FromSeconds(1));
        var sender = new HostMigrationCoordinator(new TestMigrationProvider([1, 2, 3]), "peer-host", "peer-host", TimeSpan.FromSeconds(1));
        using var wire = new CapturingTransport();
        Assert.True(sender.TrySendSnapshot(wire, new NetConnectionId(1), capturedAt));
        foreach (byte[] packet in wire.Packets)
        {
            coordinator.TryAcceptSnapshot(NetChannelKind.ReliableOrdered, "peer-host", packet, capturedAt);
        }

        using var signaling = new TestSignalingClient("peer-z");
        HostMigrationResult stale = await coordinator.TryPromoteAsync(
            new[] { "peer-z" },
            capturedAt.AddSeconds(2),
            signaling,
            (_, _) => ValueTask.FromResult(true));
        Assert.False(stale.Succeeded);
        Assert.Contains("older", stale.FailureReason, StringComparison.Ordinal);

        HostMigrationResult notElected = await coordinator.TryPromoteAsync(
            new[] { "peer-a", "peer-z" },
            capturedAt.AddMilliseconds(500),
            signaling,
            (_, _) => ValueTask.FromResult(true));
        Assert.False(notElected.Succeeded);
        Assert.Contains("election", notElected.FailureReason, StringComparison.Ordinal);
    }

    [Fact]
    public void HostMigrationCoordinator_RejectsInconsistentLengthAndOutOfRangeTimestamp()
    {
        DateTimeOffset capturedAt = DateTimeOffset.UtcNow;
        using var wire = new CapturingTransport();
        var sender = new HostMigrationCoordinator(
            new TestMigrationProvider(Enumerable.Range(0, 3_000).Select(value => (byte)value).ToArray()),
            "peer-host",
            "peer-host",
            TimeSpan.FromSeconds(2));
        var receiver = new HostMigrationCoordinator(
            new TestMigrationProvider([]),
            "peer-backup",
            "peer-host",
            TimeSpan.FromSeconds(2));

        Assert.True(sender.TrySendSnapshot(wire, new NetConnectionId(1), capturedAt));
        Assert.False(receiver.TryAcceptSnapshot(NetChannelKind.ReliableOrdered, "peer-host", wire.Packets[0], capturedAt.AddSeconds(1)));
        byte[] inconsistentLength = wire.Packets[1].ToArray();
        int originalLength = BinaryPrimitives.ReadInt32LittleEndian(inconsistentLength.AsSpan(9));
        BinaryPrimitives.WriteInt32LittleEndian(inconsistentLength.AsSpan(9), originalLength + 1);
        Assert.False(receiver.TryAcceptSnapshot(NetChannelKind.ReliableOrdered, "peer-host", inconsistentLength, capturedAt.AddSeconds(1)));
        Assert.False(receiver.TryAcceptSnapshot(NetChannelKind.ReliableOrdered, "peer-host", wire.Packets[2], capturedAt.AddSeconds(1)));

        byte[] invalidTimestamp = wire.Packets[0].ToArray();
        BinaryPrimitives.WriteInt64LittleEndian(invalidTimestamp.AsSpan(17), long.MaxValue);
        Assert.False(receiver.TryAcceptSnapshot(NetChannelKind.ReliableOrdered, "peer-host", invalidTimestamp, capturedAt.AddSeconds(1)));
    }

    [Fact]
    public async Task HostMigrationCoordinator_DoesNotReplaceNewerSnapshotWithStaleSequence()
    {
        DateTimeOffset firstCapturedAt = DateTimeOffset.UtcNow;
        using var wire = new CapturingTransport();
        var hostProvider = new TestMigrationProvider([1, 2, 3]);
        var host = new HostMigrationCoordinator(hostProvider, "peer-host", "peer-host", TimeSpan.FromSeconds(2));
        var backupProvider = new TestMigrationProvider([]);
        var backup = new HostMigrationCoordinator(backupProvider, "peer-backup", "peer-host", TimeSpan.FromSeconds(2));
        Assert.True(host.TrySendSnapshot(wire, new NetConnectionId(1), firstCapturedAt));
        byte[][] firstSnapshotPackets = wire.Packets.ToArray();

        hostProvider.State = [8, 9, 10];
        DateTimeOffset secondCapturedAt = firstCapturedAt.AddMilliseconds(100);
        Assert.True(host.TrySendSnapshot(wire, new NetConnectionId(1), secondCapturedAt));
        byte[][] secondSnapshotPackets = wire.Packets.Skip(firstSnapshotPackets.Length).ToArray();
        foreach (byte[] packet in secondSnapshotPackets)
        {
            backup.TryAcceptSnapshot(NetChannelKind.ReliableOrdered, "peer-host", packet, secondCapturedAt.AddMilliseconds(10));
        }

        foreach (byte[] packet in firstSnapshotPackets)
        {
            Assert.False(backup.TryAcceptSnapshot(NetChannelKind.ReliableOrdered, "peer-host", packet, secondCapturedAt.AddMilliseconds(10)));
        }

        using var signaling = new TestSignalingClient("peer-backup");
        HostMigrationResult result = await backup.TryPromoteAsync(
            new[] { "peer-backup" },
            secondCapturedAt.AddMilliseconds(500),
            signaling,
            (_, _) => ValueTask.FromResult(true));

        Assert.True(result.Succeeded);
        Assert.Equal(hostProvider.State, backupProvider.RestoredState);
    }

    [Fact]
    public async Task HostMigrationCoordinator_ChecksSignalingBeforeRestoreAndBoundsUncooperativeSend()
    {
        DateTimeOffset capturedAt = DateTimeOffset.UtcNow;
        using var wire = new CapturingTransport();
        var sender = new HostMigrationCoordinator(new TestMigrationProvider([1, 2, 3]), "peer-host", "peer-host", TimeSpan.FromSeconds(2));
        var provider = new TestMigrationProvider([]);
        var receiver = new HostMigrationCoordinator(provider, "peer-backup", "peer-host", TimeSpan.FromSeconds(2));
        Assert.True(sender.TrySendSnapshot(wire, new NetConnectionId(1), capturedAt));
        foreach (byte[] packet in wire.Packets)
        {
            receiver.TryAcceptSnapshot(NetChannelKind.ReliableOrdered, "peer-host", packet, capturedAt.AddMilliseconds(10));
        }

        using var disconnectedSignaling = new TestSignalingClient("peer-backup", connected: false);
        HostMigrationResult ineligible = await receiver.TryPromoteAsync(
            new[] { "peer-backup" },
            capturedAt.AddMilliseconds(100),
            disconnectedSignaling,
            (_, _) => ValueTask.FromResult(true));
        Assert.False(ineligible.Succeeded);
        Assert.Equal(0, provider.RestoreCount);

        using var blockedSignaling = new TestSignalingClient("peer-backup", blockSend: true);
        var timer = Stopwatch.StartNew();
        Task<HostMigrationResult> promotion = receiver.TryPromoteAsync(
            new[] { "peer-backup" },
            capturedAt.AddMilliseconds(100),
            blockedSignaling,
            (_, _) => ValueTask.FromResult(true)).AsTask();
        Task completed = await Task.WhenAny(promotion, Task.Delay(TimeSpan.FromSeconds(4)));
        Assert.Same(promotion, completed);
        HostMigrationResult timedOut = await promotion;
        Assert.False(timedOut.Succeeded);
        Assert.Contains("deadline", timedOut.FailureReason, StringComparison.Ordinal);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(4));
    }

    [Theory]
    [InlineData(-5)]
    [InlineData(5)]
    public async Task HostMigrationCoordinator_UsesBackupClockAndHostLossTimeForSnapshotFreshness(int hostClockSkewSeconds)
    {
        DateTimeOffset backupReceivedAt = DateTimeOffset.UtcNow;
        DateTimeOffset hostCapturedAt = backupReceivedAt.AddSeconds(hostClockSkewSeconds);
        using var wire = new CapturingTransport();
        var sender = new HostMigrationCoordinator(
            new TestMigrationProvider([1, 2, 3]),
            "peer-host",
            "peer-host",
            TimeSpan.FromSeconds(1));
        var provider = new TestMigrationProvider([]);
        var receiver = new HostMigrationCoordinator(provider, "peer-backup", "peer-host", TimeSpan.FromSeconds(1));
        Assert.True(sender.TrySendSnapshot(wire, new NetConnectionId(1), hostCapturedAt));
        foreach (byte[] packet in wire.Packets)
        {
            receiver.TryAcceptSnapshot(NetChannelKind.ReliableOrdered, "peer-host", packet, backupReceivedAt);
        }

        await Task.Delay(TimeSpan.FromMilliseconds(1_100));
        using var signaling = new TestSignalingClient("peer-backup");
        HostMigrationResult result = await receiver.TryPromoteAsync(
            new[] { "peer-backup" },
            backupReceivedAt.AddMilliseconds(500),
            signaling,
            (_, _) => ValueTask.FromResult(true));

        Assert.True(result.Succeeded);
        Assert.Equal(TimeSpan.FromMilliseconds(500), result.SnapshotAge);
        Assert.Equal(new byte[] { 1, 2, 3 }, provider.RestoredState);
    }

    private sealed class TestMigrationProvider(byte[] state) : IHostMigrationProvider
    {
        public byte[] State { get; set; } = state;
        public byte[]? RestoredState { get; private set; }
        public int RestoreCount { get; private set; }
        public bool CanPromoteToHost => true;

        public int WriteMigrationSnapshot(Span<byte> destination)
        {
            State.CopyTo(destination);
            return State.Length;
        }

        public bool TryRestoreMigrationSnapshot(ReadOnlySpan<byte> snapshot)
        {
            RestoreCount++;
            RestoredState = snapshot.ToArray();
            return true;
        }

        public string SelectBackupHost(ReadOnlySpan<string> activePeerIds)
        {
            string selected = activePeerIds[0];
            for (int i = 1; i < activePeerIds.Length; i++)
            {
                if (string.CompareOrdinal(activePeerIds[i], selected) < 0)
                {
                    selected = activePeerIds[i];
                }
            }

            return selected;
        }
    }

    private sealed class CapturingTransport : INetTransport
    {
        public List<byte[]> Packets { get; } = [];
        public bool IsServer => true;
        public PacketBufferPool BufferPool { get; } = new();
        public bool TryPollEvent(out NetTransportEvent transportEvent)
        {
            transportEvent = default;
            return false;
        }

        public bool TrySend(NetConnectionId connectionId, NetChannelKind channel, ReadOnlySpan<byte> payload)
        {
            Packets.Add(payload.ToArray());
            return true;
        }

        public void Disconnect(NetConnectionId connectionId)
        {
        }

        public void Dispose() => BufferPool.Dispose();
    }

    private sealed class TestSignalingClient(string peerId, bool connected = true, bool blockSend = false) : ISignalingClient
    {
        public List<SignalingMessage> SentMessages { get; } = [];
        private readonly TaskCompletionSource _blockedSend = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string LocalPeerId => peerId;
        public bool IsConnected => connected;
        public ValueTask ConnectAsync(Uri endpoint, string sessionId, string authToken, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask SendAsync(SignalingMessage message, CancellationToken cancellationToken = default)
        {
            if (blockSend)
            {
                return new ValueTask(_blockedSend.Task);
            }

            SentMessages.Add(message);
            return ValueTask.CompletedTask;
        }

        public bool TryDequeueMessage(out SignalingMessage message)
        {
            message = default;
            return false;
        }

        public ValueTask<TurnCredential> RequestTurnCredentialAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(default(TurnCredential));

        public void Dispose()
        {
        }
    }
}
