using System.Runtime.CompilerServices;
using Aibou.Core.Jobs;
using Aibou.Networking;
using Aibou.World;

namespace Aibou.World.Networking;

/// <summary>
/// Implements the Iris-inspired replication pipeline: SoA component polling with poll-frequency classes, shared K-baseline rings with per-connection sparse baseline sets, spatial interest filtering with hysteresis, priority accumulation, bit-budgeted serialization, and optional parallel per-connection writes via <see cref="JobScheduler"/> with zero steady-state allocations.
/// </summary>
public sealed partial class ReplicationManager
{
    /// <summary>Default packet budget per connection per fixed tick, for both immediate and deferred sends.</summary>
    public const int DefaultMaxPacketsPerTick = 16;

    private const byte FlagHasReplicationData = 1 << 0;
    private const byte FlagAckOnly = 1 << 1;

    private const byte OpEnd = 0;
    private const byte OpCreate = 1;
    private const byte OpUpdate = 2;
    private const byte OpDestroy = 3;

    private const byte ObjInvalid = 0;
    private const byte ObjWaitOnCreateAck = 1;
    private const byte ObjCreated = 2;
    private const byte ObjWaitOnDestroyAck = 3;

    private const int ResendTimeoutTicks = 20;
    private const int MaxRecordsPerPacket = 512;

    private readonly INetComponentStore[] _stores;
    private readonly int _maxNetEntities;
    private readonly int _maxConnections;
    private int _maxPacketsPerTick;
    private readonly int _sentPacketRingSize;
    private readonly int _sentPacketRingMask;
    private readonly int _sentRecordRingCapacity;
    private readonly int _sentRecordRingMask;

    // Server-side network entity allocation & active list (flat arrays, 0 B steady-state).
    private readonly byte[] _netGenerations;
    private readonly int[] _freeNetIndices;
    private int _freeNetCount;
    private readonly NetEntityId[] _slotNetIds;
    private readonly EntityId[] _slotEntities;
    private readonly bool[] _slotActive;
    private readonly bool[] _slotPendingDestroy;
    private readonly int[] _pendingDestroyRefCount;
    private readonly int[] _activeNetIndices;
    private readonly int[] _activePosByNetIndex;
    private int _activeObjectCount;

    // Per-entity Wave 4 metadata (poll frequency, interest policy, priority).
    private readonly int[] _pollFrequency;
    private readonly uint[] _lastPolledTick;
    private readonly bool[] _hasPolledOnce;
    private bool _hasCustomPollFrequency;
    private readonly NetInterestPolicy[] _interestPolicies;
    private readonly NetConnectionId[] _entityOwners;
    private readonly uint[] _entityTeamMasks;
    private readonly float[] _entityBasePriorities;
    private readonly int[] _alwaysRelevantBuffer;
    private int _alwaysRelevantCount;
    private int _alwaysRelevantPolicyCount;
    private readonly int[] _ownerOnlyBuffer;
    private int _ownerOnlyCount;
    private int _ownerOnlyPolicyCount;
    private uint _internalPollTick;
    private uint _lastServerTick;

    // Quality telemetry counters (0 B steady-state).
    private long _spawnAckCount;
    private long _maxSpawnLatencyTicks;
    private long _totalSpawnLatencyTicks;
    private long _destroyAckCount;
    private long _maxDestroyLatencyTicks;
    private long _totalDestroyLatencyTicks;
    private long _evictionFallbackBaselineOffset;
    private int _starvationThresholdTicks = 10;

    // Per-connection sparse state (server uses 0.._maxConnections-1; client uses slot 0).
    private readonly ConnectionState[] _connections;
    private readonly int[] _activeConnectionSlots;
    private NetTransportEvent[]? _pendingCommitEvents;
    private readonly object _pendingCommitGate = new();
    private readonly Action<EntityWorld> _commitPendingTransportEvents;
    private readonly Action _discardPendingTransportEvents;
    private int _pendingCommitHead;
    private int _pendingCommitCount;
    private int _pendingCommitCapacity = 256;
    private int _maxEventsPerCommit = 64;
    private bool _pendingCommitScheduled;
    private EntityWorld? _pendingCommitWorld;

    // Client-side per-netIndex destroyed-generation tombstones (0 = none) + destroy tick to reject stale reordered creates while permitting scope re-entry.
    private readonly byte[] _clientDestroyedGen;
    private readonly uint[] _clientDestroyedTick;

    // Cached delegates for allocation-free JobScheduler dispatches.
    private readonly JobRangeDelegate _parallelPollDelegate;
    private readonly JobRangeDelegate _parallelWriteDelegate;
    private NetTick _pollTickRef;
    private NetTick _parallelWriteTick;

    /// <summary>
    /// Initializes a new instance of the <see cref="ReplicationManager"/> class using the default shared K-baseline ring depth (4) and sparse per-connection scope cap.
    /// </summary>
    /// <param name="role">Whether this manager runs on the authoritative server or a client.</param>
    /// <param name="registry">The component registry defining the replicated schema and <see cref="NetComponentRegistry.ProtocolHash"/>.</param>
    /// <param name="maxNetEntities">The maximum number of simultaneously replicated network entities.</param>
    /// <param name="maxLocalEntities">The maximum number of host-local ECS entity slots.</param>
    /// <param name="maxConnections">The maximum number of concurrent peer connections.</param>
    /// <param name="maxPacketsPerTick">The maximum number of MTU packets emitted per connection per fixed tick.</param>
    public ReplicationManager(
        ReplicationRole role,
        NetComponentRegistry registry,
        int maxNetEntities = 2048,
        int maxLocalEntities = 131072,
        int maxConnections = 8,
        int maxPacketsPerTick = DefaultMaxPacketsPerTick)
        : this(
            role,
            registry,
            maxNetEntities,
            maxLocalEntities,
            maxConnections,
            maxPacketsPerTick,
            baselineRingDepth: 4,
            maxInScopePerConnection: maxConnections <= 16 ? System.Math.Max(1024, maxNetEntities) : 1024)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ReplicationManager"/> class with explicit shared K-baseline ring depth, per-connection sparse scope capacity, and sent-record ring capacities.
    /// </summary>
    /// <param name="role">Whether this manager runs on the authoritative server or a client.</param>
    /// <param name="registry">The component registry defining the replicated schema and <see cref="NetComponentRegistry.ProtocolHash"/>.</param>
    /// <param name="maxNetEntities">The maximum number of simultaneously replicated network entities.</param>
    /// <param name="maxLocalEntities">The maximum number of host-local ECS entity slots.</param>
    /// <param name="maxConnections">The maximum number of concurrent peer connections.</param>
    /// <param name="maxPacketsPerTick">The maximum number of MTU packets emitted per connection per fixed tick.</param>
    /// <param name="baselineRingDepth">The number of shared baseline snapshots retained per object (K, default 4).</param>
    /// <param name="maxInScopePerConnection">The maximum number of in-scope objects tracked per connection in sparse tables (default 1024).</param>
    /// <param name="sentPacketRingSize">The per-connection sent-packet ring size (rounded up to a power of two, minimum 64, default 128).</param>
    /// <param name="sentRecordRingCapacity">The per-connection sent-object record ring capacity (rounded up to a power of two, minimum 1024, default 4096).</param>
    public ReplicationManager(
        ReplicationRole role,
        NetComponentRegistry registry,
        int maxNetEntities,
        int maxLocalEntities,
        int maxConnections,
        int maxPacketsPerTick,
        int baselineRingDepth,
        int maxInScopePerConnection,
        int sentPacketRingSize = 128,
        int sentRecordRingCapacity = 4096)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxNetEntities);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLocalEntities);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxConnections);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxPacketsPerTick);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(baselineRingDepth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxInScopePerConnection);

        Role = role;
        Registry = registry;
        _maxNetEntities = maxNetEntities;
        _maxConnections = maxConnections;
        _maxPacketsPerTick = maxPacketsPerTick;
        BaselineRingDepth = baselineRingDepth;
        MaxInScopePerConnection = maxInScopePerConnection;

        _sentPacketRingSize = RoundUpPowerOfTwo(System.Math.Max(64, sentPacketRingSize));
        _sentPacketRingMask = _sentPacketRingSize - 1;
        _sentRecordRingCapacity = RoundUpPowerOfTwo(System.Math.Max(MaxRecordsPerPacket * 2, sentRecordRingCapacity));
        _sentRecordRingMask = _sentRecordRingCapacity - 1;

        EntityMap = new NetEntityMap(maxNetEntities, maxLocalEntities);
        _stores = registry.CreateRuntimeStores(
            maxNetEntities,
            maxConnections,
            _sentRecordRingCapacity,
            baselineRingDepth,
            maxInScopePerConnection);

        _netGenerations = new byte[maxNetEntities];
        _freeNetIndices = new int[maxNetEntities];
        _slotNetIds = new NetEntityId[maxNetEntities];
        _slotEntities = new EntityId[maxNetEntities];
        _slotActive = new bool[maxNetEntities];
        _slotPendingDestroy = new bool[maxNetEntities];
        _pendingDestroyRefCount = new int[maxNetEntities];
        _activeNetIndices = new int[maxNetEntities];
        _activePosByNetIndex = new int[maxNetEntities];
        Array.Fill(_activePosByNetIndex, -1);

        _pollFrequency = new int[maxNetEntities];
        Array.Fill(_pollFrequency, 1);
        _lastPolledTick = new uint[maxNetEntities];
        _hasPolledOnce = new bool[maxNetEntities];
        _interestPolicies = new NetInterestPolicy[maxNetEntities];
        _entityOwners = new NetConnectionId[maxNetEntities];
        _entityTeamMasks = new uint[maxNetEntities];
        Array.Fill(_entityTeamMasks, uint.MaxValue);
        _entityBasePriorities = new float[maxNetEntities];
        Array.Fill(_entityBasePriorities, 1.0f);
        _alwaysRelevantBuffer = new int[maxNetEntities];
        _ownerOnlyBuffer = new int[maxNetEntities];

        for (int i = 0; i < maxNetEntities; i++)
        {
            _netGenerations[i] = 1;
            _freeNetIndices[i] = maxNetEntities - 1 - i;
        }
        _freeNetCount = maxNetEntities;

        int compCount = System.Math.Max(1, _stores.Length);
        _connections = new ConnectionState[maxConnections];
        for (int i = 0; i < maxConnections; i++)
        {
            _connections[i] = new ConnectionState(
                i,
                maxInScopePerConnection,
                compCount,
                _sentPacketRingSize,
                _sentRecordRingCapacity,
                maxPacketsPerTick);
        }

        _activeConnectionSlots = new int[maxConnections];
        _commitPendingTransportEvents = CommitPendingTransportEvents;
        _discardPendingTransportEvents = DiscardPendingTransportEvents;
        _clientDestroyedGen = new byte[maxNetEntities];
        _clientDestroyedTick = new uint[maxNetEntities];

        _parallelPollDelegate = ExecuteParallelPollRange;
        _parallelWriteDelegate = ExecuteParallelWriteRange;

        EstimatedPreallocatedMemoryBytes = ComputeEstimatedPreallocatedMemoryBytes();
    }

    /// <summary>Gets whether this manager operates as a server or client.</summary>
    public ReplicationRole Role { get; }

    /// <summary>Gets the component registry used by this manager.</summary>
    public NetComponentRegistry Registry { get; }

    /// <summary>Gets the O(1) bidirectional <see cref="NetEntityId"/> to <see cref="EntityId"/> mapping table.</summary>
    public NetEntityMap EntityMap { get; }

    /// <summary>Gets the shared K-baseline ring depth per object.</summary>
    public int BaselineRingDepth { get; }

    /// <summary>Gets the maximum number of in-scope objects tracked per connection in sparse tables.</summary>
    public int MaxInScopePerConnection { get; }

    /// <summary>Gets the per-connection power-of-two sent-packet ring size.</summary>
    public int SentPacketRingSize => _sentPacketRingSize;

    /// <summary>Gets the per-connection power-of-two sent-object record ring capacity.</summary>
    public int SentRecordRingCapacity => _sentRecordRingCapacity;

    /// <summary>Gets the estimated preallocated managed memory footprint in bytes for this <see cref="ReplicationManager"/> and its internal tables.</summary>
    public long EstimatedPreallocatedMemoryBytes { get; private set; }

    /// <summary>Gets or sets the tick threshold after which a dirty object skipped due to bit budget increments <see cref="ReplicationQualityMetrics.StarvedObjectEvents"/>. Defaults to 10.</summary>
    public int StarvationThresholdTicks
    {
        get => _starvationThresholdTicks;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            _starvationThresholdTicks = value;
        }
    }

    /// <summary>Gets a zero-allocation snapshot of the current replication quality telemetry.</summary>
    public ReplicationQualityMetrics QualityMetrics
    {
        get
        {
            long starved = 0;
            long forcedRingLoss = 0;
            for (int c = 0; c < _connections.Length; c++)
            {
                starved += _connections[c].StarvedObjectEvents;
                forcedRingLoss += _connections[c].ForcedRingLossCount;
            }

            long fallbacks = System.Math.Max(0L, BaselineEvictionFallbackCount - _evictionFallbackBaselineOffset);
            return new ReplicationQualityMetrics(
                _spawnAckCount,
                _maxSpawnLatencyTicks,
                _totalSpawnLatencyTicks,
                _destroyAckCount,
                _maxDestroyLatencyTicks,
                _totalDestroyLatencyTicks,
                starved,
                fallbacks,
                forcedRingLoss);
        }
    }

    /// <summary>Resets all <see cref="QualityMetrics"/> counters to zero without allocating.</summary>
    public void ResetQualityMetrics()
    {
        _spawnAckCount = 0;
        _maxSpawnLatencyTicks = 0;
        _totalSpawnLatencyTicks = 0;
        _destroyAckCount = 0;
        _maxDestroyLatencyTicks = 0;
        _totalDestroyLatencyTicks = 0;
        for (int c = 0; c < _connections.Length; c++)
        {
            _connections[c].StarvedObjectEvents = 0;
            _connections[c].ForcedRingLossCount = 0;
        }

        _evictionFallbackBaselineOffset = BaselineEvictionFallbackCount;
    }

    /// <summary>Gets or sets the maximum number of MTU-sized packets sent per connection during a single fixed tick.</summary>
    /// <remarks>Configure between ticks. Raising the high-water mark reserves reusable deferred-send buffers for every connection.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">The budget is not positive.</exception>
    public int MaxPacketsPerTick
    {
        get => _maxPacketsPerTick;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            if (value > _connections[0].PreparedBuffers.Length)
            {
                foreach (ConnectionState connection in _connections)
                {
                    connection.ReservePreparedPackets(value);
                }
                EstimatedPreallocatedMemoryBytes = ComputeEstimatedPreallocatedMemoryBytes();
            }
            _maxPacketsPerTick = value;
        }
    }

    /// <summary>Gets or sets the lazily allocated capacity of the optional commit-boundary transport event queue.</summary>
    /// <remarks>Configure before the first <see cref="QueueTransportEventsForCommit"/> call.</remarks>
    public int PendingCommitCapacity
    {
        get => _pendingCommitCapacity;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            lock (_pendingCommitGate)
            {
                if (_pendingCommitEvents is not null)
                {
                    throw new InvalidOperationException("Commit queue capacity is fixed after its first use.");
                }

                if (value < _maxEventsPerCommit)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), "Capacity must cover the maximum commit batch.");
                }

                _pendingCommitCapacity = value;
            }
        }
    }

    /// <summary>Gets or sets the maximum transport events processed by one world command commit. Defaults to 64.</summary>
    /// <remarks>Configure before the first <see cref="QueueTransportEventsForCommit"/> call.</remarks>
    public int MaxEventsPerCommit
    {
        get => _maxEventsPerCommit;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            lock (_pendingCommitGate)
            {
                if (_pendingCommitEvents is not null)
                {
                    throw new InvalidOperationException("Commit batch size is fixed after its first use.");
                }

                if (value > _pendingCommitCapacity)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), "Batch size cannot exceed queue capacity.");
                }

                _maxEventsPerCommit = value;
            }
        }
    }

    /// <summary>Gets the number of events currently staged for a world commit.</summary>
    public int PendingCommitEventCount
    {
        get
        {
            lock (_pendingCommitGate)
            {
                return _pendingCommitCount;
            }
        }
    }

    /// <summary>Gets or sets the optional <see cref="SpatialInterestFilter"/> used to scope replicated objects per connection.</summary>
    public SpatialInterestFilter? InterestFilter { get; set; }

    /// <summary>Gets or sets the optional <see cref="NetPriorityAccumulator"/> used for prioritized, anti-starvation serialization.</summary>
    public NetPriorityAccumulator? PriorityAccumulator { get; set; }

    /// <summary>Gets or sets the optional <see cref="JobScheduler"/> used for parallel component polling and parallel per-connection writes.</summary>
    public JobScheduler? JobScheduler { get; set; }

    /// <summary>Gets the number of currently replicated active entities on a server, or mapped entities on a client.</summary>
    public int ReplicatedEntityCount => Role == ReplicationRole.Server ? _activeObjectCount : EntityMap.Count;

    /// <summary>Gets the number of currently active peer connections tracked by this manager.</summary>
    public int ActiveConnectionCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < _connections.Length; i++)
            {
                if (_connections[i].Active)
                {
                    count++;
                }
            }
            return count;
        }
    }

    /// <summary>Gets the total number of packets transmitted by this manager.</summary>
    public long PacketsSent { get; private set; }

    /// <summary>Gets the total number of bytes transmitted across all packets by this manager.</summary>
    public long TotalBytesSent { get; private set; }

    /// <summary>Gets the total number of valid packets processed by this manager.</summary>
    public long PacketsReceived { get; private set; }

    /// <summary>Gets the total number of malformed or protocol-mismatched packets dropped by this manager.</summary>
    public long PacketsDropped { get; private set; }

    /// <summary>Gets the cumulative count of delta writes that fell back to the default-state baseline due to shared K-baseline ring eviction.</summary>
    public long BaselineEvictionFallbackCount
    {
        get
        {
            long sum = 0;
            for (int s = 0; s < _stores.Length; s++)
            {
                sum += _stores[s].BaselineEvictionFallbackCount;
            }
            return sum;
        }
    }

    /// <summary>
    /// Registers a server-side <see cref="EntityId"/> for replication and allocates a stable <see cref="NetEntityId"/>.
    /// </summary>
    public NetEntityId Replicate(EntityId entityId)
    {
        if (Role != ReplicationRole.Server)
        {
            throw new InvalidOperationException("Only a Server ReplicationManager can allocate replicated entities.");
        }

        if (!entityId.IsValid)
        {
            throw new ArgumentException("EntityId must be valid.", nameof(entityId));
        }

        if (EntityMap.TryGetNetId(entityId, out NetEntityId existing))
        {
            return existing;
        }

        if (EntityMap.TryGetNetIdByEntitySlot(entityId.SlotIndex, out NetEntityId staleNetId, out EntityId staleEntity) &&
            staleEntity != entityId)
        {
            StopReplicatingNetIndex(staleNetId.Index);
        }

        if (_freeNetCount == 0)
        {
            throw new InvalidOperationException("Maximum replicated entity capacity reached.");
        }

        int netIndex = _freeNetIndices[--_freeNetCount];
        byte generation = _netGenerations[netIndex];
        var netId = new NetEntityId(netIndex, generation);

        if (!EntityMap.TryBind(netId, entityId))
        {
            _freeNetIndices[_freeNetCount++] = netIndex;
            throw new InvalidOperationException("Failed to bind NetEntityId in NetEntityMap.");
        }

        _slotNetIds[netIndex] = netId;
        _slotEntities[netIndex] = entityId;
        _slotActive[netIndex] = true;
        _slotPendingDestroy[netIndex] = false;
        _activePosByNetIndex[netIndex] = _activeObjectCount;
        _activeNetIndices[_activeObjectCount++] = netIndex;

        _pollFrequency[netIndex] = 1;
        _lastPolledTick[netIndex] = 0;
        _hasPolledOnce[netIndex] = false;
        NetInterestPolicy defaultPolicy = InterestFilter is not null ? NetInterestPolicy.Spatial : NetInterestPolicy.AlwaysRelevant;
        _interestPolicies[netIndex] = defaultPolicy;
        if (defaultPolicy == NetInterestPolicy.AlwaysRelevant)
        {
            _alwaysRelevantPolicyCount++;
        }
        _entityOwners[netIndex] = NetConnectionId.Invalid;
        _entityTeamMasks[netIndex] = uint.MaxValue;
        _entityBasePriorities[netIndex] = 1.0f;
        _pendingDestroyRefCount[netIndex] = 0;

        for (int s = 0; s < _stores.Length; s++)
        {
            _stores[s].ClearEntity(netIndex, _maxConnections);
        }

        if (InterestFilter is null)
        {
            for (int c = 0; c < _connections.Length; c++)
            {
                ConnectionState conn = _connections[c];
                if (!conn.Active)
                {
                    continue;
                }

                if (conn.Objects.TryGetOrAdd(netIndex, conn.RelevantMarkFrame, ObjWaitOnCreateAck, out int denseIdx, out _))
                {
                    conn.Objects.ObjectState[denseIdx] = ObjWaitOnCreateAck;
                    conn.Objects.ObjectInFlightCount[denseIdx] = 0;
                    conn.Objects.StateEnteredTick[denseIdx] = _lastServerTick;
                    conn.Objects.SetAllComponentsDirty(denseIdx, _stores);
                }
            }
        }

        return netId;
    }

    /// <summary>
    /// Configures the poll frequency class (in ticks between polls) for a replicated entity.
    /// Use values greater than 1 (for example, 30) for static or low-frequency props.
    /// </summary>
    public void SetPollFrequency(EntityId entityId, int pollIntervalTicks)
    {
        if (EntityMap.TryGetNetId(entityId, out NetEntityId netId))
        {
            SetPollFrequency(netId, pollIntervalTicks);
        }
    }

    /// <summary>
    /// Configures the poll frequency class (in ticks between polls) for <paramref name="netId"/>.
    /// </summary>
    public void SetPollFrequency(NetEntityId netId, int pollIntervalTicks)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pollIntervalTicks);
        if (netId.IsValid && (uint)netId.Index < (uint)_maxNetEntities && _slotActive[netId.Index])
        {
            _pollFrequency[netId.Index] = pollIntervalTicks;
            if (pollIntervalTicks > 1)
            {
                _hasCustomPollFrequency = true;
            }
        }
    }

    /// <summary>
    /// Gets the configured poll interval in ticks for <paramref name="netId"/>.
    /// </summary>
    public int GetPollFrequency(NetEntityId netId)
    {
        if (netId.IsValid && (uint)netId.Index < (uint)_maxNetEntities && _slotActive[netId.Index])
        {
            return _pollFrequency[netId.Index];
        }

        return 1;
    }

    /// <summary>
    /// Configures the interest policy, ownership, team visibility mask, and base replication priority for <paramref name="netId"/>.
    /// </summary>
    public void SetReplicationPolicy(
        NetEntityId netId,
        NetInterestPolicy policy,
        NetConnectionId owner = default,
        uint teamMask = uint.MaxValue,
        float basePriority = 1.0f)
    {
        if (!netId.IsValid || (uint)netId.Index >= (uint)_maxNetEntities || !_slotActive[netId.Index])
        {
            return;
        }

        int idx = netId.Index;
        NetInterestPolicy prevPolicy = _interestPolicies[idx];
        if (prevPolicy != policy)
        {
            if (prevPolicy == NetInterestPolicy.AlwaysRelevant)
            {
                _alwaysRelevantPolicyCount--;
            }
            else if (prevPolicy == NetInterestPolicy.OwnerOnly)
            {
                _ownerOnlyPolicyCount--;
            }

            if (policy == NetInterestPolicy.AlwaysRelevant)
            {
                _alwaysRelevantPolicyCount++;
            }
            else if (policy == NetInterestPolicy.OwnerOnly)
            {
                _ownerOnlyPolicyCount++;
            }
        }

        _interestPolicies[idx] = policy;
        _entityOwners[idx] = owner;
        _entityTeamMasks[idx] = teamMask;
        _entityBasePriorities[idx] = basePriority > 0f && float.IsFinite(basePriority) ? basePriority : 1.0f;
    }

    /// <summary>
    /// Updates the spatial view parameters for <paramref name="connectionId"/> used by <see cref="InterestFilter"/> and <see cref="PriorityAccumulator"/>.
    /// </summary>
    public void SetConnectionView(NetConnectionId connectionId, in NetConnectionView view)
    {
        int slot = FindConnectionSlot(connectionId);
        if (slot >= 0)
        {
            _connections[slot].View = view;
        }
    }

    /// <summary>
    /// Sets the per-send-tick bit budget for <paramref name="connectionId"/>. Pass 0 to use the full safe MTU payload budget.
    /// </summary>
    public void SetConnectionBitBudget(NetConnectionId connectionId, int bitsPerSendTick)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bitsPerSendTick);
        int slot = FindConnectionSlot(connectionId);
        if (slot >= 0)
        {
            _connections[slot].BitBudgetPerTick = bitsPerSendTick;
        }
    }

    /// <summary>
    /// Stops replicating <paramref name="entityId"/> and schedules reliable destroy replication to all active connections.
    /// </summary>
    public void StopReplicating(EntityId entityId)
    {
        if (Role != ReplicationRole.Server)
        {
            return;
        }

        if (!EntityMap.TryGetNetId(entityId, out NetEntityId netId))
        {
            return;
        }

        StopReplicatingNetIndex(netId.Index);
    }

    internal void StopReplicatingNetIndex(int netIndex)
    {
        if (Role != ReplicationRole.Server || (uint)netIndex >= (uint)_maxNetEntities)
        {
            return;
        }

        if (!_slotActive[netIndex] || _slotPendingDestroy[netIndex])
        {
            return;
        }

        _slotPendingDestroy[netIndex] = true;
        _slotEntities[netIndex] = EntityId.Invalid;
        EntityMap.Unbind(_slotNetIds[netIndex]);
        InterestFilter?.Grid.Remove(netIndex);
        InterestFilter?.ClearObject(netIndex);
        PriorityAccumulator?.ClearObject(netIndex);

        int waitingCount = 0;
        for (int c = 0; c < _connections.Length; c++)
        {
            ConnectionState conn = _connections[c];
            if (!conn.Active)
            {
                continue;
            }

            int denseIdx = conn.Objects.FindDenseIndex(netIndex);
            if (denseIdx < 0)
            {
                continue;
            }

            byte state = conn.Objects.ObjectState[denseIdx];
            if (state == ObjWaitOnCreateAck)
            {
                if (conn.Objects.ObjectInFlightCount[denseIdx] > 0)
                {
                    conn.Objects.ObjectState[denseIdx] = ObjWaitOnDestroyAck;
                    conn.Objects.StateEnteredTick[denseIdx] = _lastServerTick;
                    waitingCount++;
                }
                else
                {
                    conn.Objects.RemoveAtDense(denseIdx);
                }
            }
            else if (state == ObjCreated)
            {
                conn.Objects.ObjectState[denseIdx] = ObjWaitOnDestroyAck;
                conn.Objects.StateEnteredTick[denseIdx] = _lastServerTick;
                waitingCount++;
            }
            else if (state == ObjWaitOnDestroyAck)
            {
                waitingCount++;
            }
        }

        _pendingDestroyRefCount[netIndex] = waitingCount;
        if (waitingCount == 0)
        {
            ReleaseNetSlot(netIndex);
        }
    }








    private void ClearClientFieldOrderForNetIndex(int netIndex)
    {
        for (int s = 0; s < _stores.Length; s++)
        {
            _stores[s].ClearClientFieldOrder(netIndex);
        }
    }

    private static bool IsGenerationAtOrBefore(byte candidate, byte tombstone)
    {
        if (candidate == tombstone)
        {
            return true;
        }

        int forwardDist = candidate >= tombstone
            ? candidate - tombstone
            : (255 - tombstone) + candidate;
        return forwardDist >= 128;
    }

    private void ReleaseNetSlot(int netIndex)
    {
        if (!_slotActive[netIndex])
        {
            return;
        }

        NetInterestPolicy prevPolicy = _interestPolicies[netIndex];
        if (prevPolicy == NetInterestPolicy.AlwaysRelevant && _alwaysRelevantPolicyCount > 0)
        {
            _alwaysRelevantPolicyCount--;
        }
        else if (prevPolicy == NetInterestPolicy.OwnerOnly && _ownerOnlyPolicyCount > 0)
        {
            _ownerOnlyPolicyCount--;
        }

        _slotActive[netIndex] = false;
        _slotPendingDestroy[netIndex] = false;
        _pendingDestroyRefCount[netIndex] = 0;
        _slotNetIds[netIndex] = NetEntityId.Invalid;
        _slotEntities[netIndex] = EntityId.Invalid;

        int pos = _activePosByNetIndex[netIndex];
        if (pos >= 0)
        {
            int lastPos = --_activeObjectCount;
            if (pos != lastPos)
            {
                int movedNetIndex = _activeNetIndices[lastPos];
                _activeNetIndices[pos] = movedNetIndex;
                _activePosByNetIndex[movedNetIndex] = pos;
            }
            _activePosByNetIndex[netIndex] = -1;
        }

        for (int s = 0; s < _stores.Length; s++)
        {
            _stores[s].ClearEntity(netIndex, _maxConnections);
        }

        InterestFilter?.Grid.Remove(netIndex);
        InterestFilter?.ClearObject(netIndex);
        PriorityAccumulator?.ClearObject(netIndex);

        byte nextGen = unchecked((byte)(_netGenerations[netIndex] + 1));
        if (nextGen == 0)
        {
            nextGen = 1;
        }

        _netGenerations[netIndex] = nextGen;
        _freeNetIndices[_freeNetCount++] = netIndex;
    }

    private int FindConnectionSlot(NetConnectionId connectionId)
    {
        for (int i = 0; i < _connections.Length; i++)
        {
            if (_connections[i].Active && _connections[i].ConnectionId == connectionId)
            {
                return i;
            }
        }

        return -1;
    }

    private static void UpdateRemoteAckWindow(ConnectionState conn, ushort remoteSeq)
    {
        if (!conn.HasRemoteSequence)
        {
            conn.HasRemoteSequence = true;
            conn.RemoteSequence = remoteSeq;
            conn.RemoteAckBits = 0;
            return;
        }

        int diff = SequenceDiff(remoteSeq, conn.RemoteSequence);
        if (diff > 0)
        {
            if (diff <= 32)
            {
                conn.RemoteAckBits = (conn.RemoteAckBits << diff) | (1u << (diff - 1));
            }
            else
            {
                conn.RemoteAckBits = 0;
            }

            conn.RemoteSequence = remoteSeq;
        }
        else if (diff < 0)
        {
            int back = -diff;
            if (back <= 32)
            {
                conn.RemoteAckBits |= 1u << (back - 1);
            }
        }
    }

    private static int SequenceDiff(ushort a, ushort b) => unchecked((short)(a - b));

    private static int RoundUpPowerOfTwo(int value)
    {
        int p = 1;
        while (p < value && p < (1 << 30))
        {
            p <<= 1;
        }
        return p;
    }

    private long ComputeEstimatedPreallocatedMemoryBytes()
    {
        long total =
            _netGenerations.LongLength +
            (_freeNetIndices.LongLength * sizeof(int)) +
            (_slotNetIds.LongLength * Unsafe.SizeOf<NetEntityId>()) +
            (_slotEntities.LongLength * Unsafe.SizeOf<EntityId>()) +
            _slotActive.LongLength +
            _slotPendingDestroy.LongLength +
            (_pendingDestroyRefCount.LongLength * sizeof(int)) +
            (_activeNetIndices.LongLength * sizeof(int)) +
            (_activePosByNetIndex.LongLength * sizeof(int)) +
            (_pollFrequency.LongLength * sizeof(int)) +
            (_lastPolledTick.LongLength * sizeof(uint)) +
            _hasPolledOnce.LongLength +
            (_interestPolicies.LongLength * sizeof(byte)) +
            (_entityOwners.LongLength * Unsafe.SizeOf<NetConnectionId>()) +
            (_entityTeamMasks.LongLength * sizeof(uint)) +
            (_entityBasePriorities.LongLength * sizeof(float)) +
            (_alwaysRelevantBuffer.LongLength * sizeof(int)) +
            (_ownerOnlyBuffer.LongLength * sizeof(int)) +
            (_activeConnectionSlots.LongLength * sizeof(int)) +
            _clientDestroyedGen.LongLength +
            (_clientDestroyedTick.LongLength * sizeof(uint)) +
            // NetEntityMap tables: netToEntity + entityToNet + entityBoundId
            ((long)EntityMap.MaxNetEntities * Unsafe.SizeOf<EntityId>()) +
            ((long)EntityMap.MaxLocalEntities * (Unsafe.SizeOf<NetEntityId>() + Unsafe.SizeOf<EntityId>()));

        for (int s = 0; s < _stores.Length; s++)
        {
            total += _stores[s].EstimatedMemoryBytes;
        }

        for (int c = 0; c < _connections.Length; c++)
        {
            total += _connections[c].EstimatedMemoryBytes;
        }

        return total;
    }

    private struct SentPacketRecord(bool active, ushort sequence, uint sentAtTick, long recordStart, int recordCount)
    {
        public bool Active = active;
        public ushort Sequence = sequence;
        public uint SentAtTick = sentAtTick;
        public long RecordStart = recordStart;
        public int RecordCount = recordCount;
    }

    private readonly struct SentObjectRecord(ushort sequence, int netIndex, byte generation, byte op, uint componentMask, int snapshotSlot)
    {
        public readonly ushort Sequence = sequence;
        public readonly int NetIndex = netIndex;
        public readonly byte Generation = generation;
        public readonly byte Op = op;
        public readonly uint ComponentMask = componentMask;
        public readonly int SnapshotSlot = snapshotSlot;
    }

    private sealed class ConnectionState
    {
        public readonly int SlotIndex;
        public bool Active;
        public NetConnectionId ConnectionId;
        public NetConnectionView View;
        public uint RelevantMarkFrame;
        public int BitBudgetPerTick;
        public ushort LocalSequence;
        public long NextPacketSeq = 1;
        public long OldestUnreclaimedPacketSeq = 1;
        public ushort RemoteSequence;
        public uint RemoteAckBits;
        public bool HasRemoteSequence;
        public bool NeedsAckSend;
        public int ObjectCursor;
        public long SentRecordHead;
        public long SentRecordTail;
        public int PreparedPacketCount;
        public long StarvedObjectEvents;
        public long ForcedRingLossCount;

        public readonly SparseConnectionObjectTable Objects;
        public readonly SentPacketRecord[] SentPackets;
        public readonly SentObjectRecord[] SentRecords;
        public readonly ulong[] SentFieldMasks;
        public readonly int[] ScratchRelevant;
        public readonly int[] ScratchDirty;
        public readonly int[] ScratchSelected;
        public byte[][] PreparedBuffers = [];
        public int[] PreparedPacketLengths = [];

        public long EstimatedMemoryBytes
        {
            get
            {
                long total =
                    Objects.EstimatedMemoryBytes +
                    (SentPackets.LongLength * Unsafe.SizeOf<SentPacketRecord>()) +
                    (SentRecords.LongLength * Unsafe.SizeOf<SentObjectRecord>()) +
                    (SentFieldMasks.LongLength * sizeof(ulong)) +
                    (ScratchRelevant.LongLength * sizeof(int)) +
                    (ScratchDirty.LongLength * sizeof(int)) +
                    (ScratchSelected.LongLength * sizeof(int)) +
                    (PreparedPacketLengths.LongLength * sizeof(int));

                for (int i = 0; i < PreparedBuffers.Length; i++)
                {
                    total += PreparedBuffers[i].LongLength;
                }

                return total;
            }
        }

        public ConnectionState(
            int slotIndex,
            int maxInScope,
            int componentCount,
            int sentPacketRingSize,
            int sentRecordRingCapacity,
            int maxPreparedPackets)
        {
            SlotIndex = slotIndex;
            Objects = new SparseConnectionObjectTable(maxInScope, componentCount);
            SentPackets = new SentPacketRecord[sentPacketRingSize];
            SentRecords = new SentObjectRecord[sentRecordRingCapacity];
            SentFieldMasks = new ulong[sentRecordRingCapacity * componentCount];
            ScratchRelevant = new int[maxInScope * 2];
            ScratchDirty = new int[maxInScope];
            ScratchSelected = new int[maxInScope];
            ReservePreparedPackets(maxPreparedPackets);
        }

        public void ReservePreparedPackets(int capacity)
        {
            int previous = PreparedBuffers.Length;
            Array.Resize(ref PreparedBuffers, capacity);
            PreparedPacketLengths = new int[capacity];
            for (int i = previous; i < capacity; i++)
            {
                PreparedBuffers[i] = new byte[PacketBufferPool.SafePayloadBudget];
            }
        }

        public void Reset(NetConnectionId connectionId)
        {
            Clear();
            Active = true;
            ConnectionId = connectionId;
            View = new NetConnectionView(connectionId, 0f, 0f, 256f);
        }

        public void Clear()
        {
            Active = false;
            ConnectionId = NetConnectionId.Invalid;
            View = default;
            BitBudgetPerTick = 0;
            LocalSequence = 0;
            NextPacketSeq = 1;
            OldestUnreclaimedPacketSeq = 1;
            RemoteSequence = 0;
            RemoteAckBits = 0;
            HasRemoteSequence = false;
            NeedsAckSend = false;
            ObjectCursor = 0;
            SentRecordHead = 0;
            SentRecordTail = 0;
            PreparedPacketCount = 0;

            Objects.Clear();
            Array.Clear(SentPackets, 0, SentPackets.Length);
            Array.Clear(SentRecords, 0, SentRecords.Length);
            Array.Clear(SentFieldMasks, 0, SentFieldMasks.Length);
        }
    }
}
