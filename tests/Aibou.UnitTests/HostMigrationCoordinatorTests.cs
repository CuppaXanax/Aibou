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
        Assert.Equal(TimeSpan.FromSeconds(1), result.SnapshotAge);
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

    private sealed class TestMigrationProvider(byte[] state) : IHostMigrationProvider
    {
        public byte[] State { get; } = state;
        public byte[]? RestoredState { get; private set; }
        public bool CanPromoteToHost => true;

        public int WriteMigrationSnapshot(Span<byte> destination)
        {
            State.CopyTo(destination);
            return State.Length;
        }

        public bool TryRestoreMigrationSnapshot(ReadOnlySpan<byte> snapshot)
        {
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

    private sealed class TestSignalingClient(string peerId) : ISignalingClient
    {
        public List<SignalingMessage> SentMessages { get; } = [];
        public string LocalPeerId => peerId;
        public bool IsConnected => true;
        public ValueTask ConnectAsync(Uri endpoint, string sessionId, string authToken, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask SendAsync(SignalingMessage message, CancellationToken cancellationToken = default)
        {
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
