using System.Runtime.CompilerServices;
using Aibou.Core.Jobs;
using Aibou.Networking;
using Aibou.World;

namespace Aibou.World.Networking;

/// <summary>
/// Implements the Iris-inspired replication pipeline: SoA component polling with poll-frequency classes, shared K-baseline rings with per-connection sparse baseline sets, spatial interest filtering with hysteresis, priority accumulation, bit-budgeted serialization, and optional parallel per-connection writes via <see cref="JobScheduler"/> with zero steady-state allocations.
/// </summary>
public sealed class ReplicationManager
{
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
        int maxPacketsPerTick = 16)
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
        MaxPacketsPerTick = maxPacketsPerTick;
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
        int maxPreparedPackets = System.Math.Clamp(maxPacketsPerTick, 1, 16);
        _connections = new ConnectionState[maxConnections];
        for (int i = 0; i < maxConnections; i++)
        {
            _connections[i] = new ConnectionState(
                i,
                maxInScopePerConnection,
                compCount,
                _sentPacketRingSize,
                _sentRecordRingCapacity,
                maxPreparedPackets);
        }

        _activeConnectionSlots = new int[maxConnections];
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
    public long EstimatedPreallocatedMemoryBytes { get; }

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
    public int MaxPacketsPerTick { get; set; }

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
                if (_connections[i].Active) count++;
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
                if (!conn.Active) continue;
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
            if (prevPolicy == NetInterestPolicy.AlwaysRelevant) _alwaysRelevantPolicyCount--;
            else if (prevPolicy == NetInterestPolicy.OwnerOnly) _ownerOnlyPolicyCount--;

            if (policy == NetInterestPolicy.AlwaysRelevant) _alwaysRelevantPolicyCount++;
            else if (policy == NetInterestPolicy.OwnerOnly) _ownerOnlyPolicyCount++;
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
            if (!conn.Active) continue;

            int denseIdx = conn.Objects.FindDenseIndex(netIndex);
            if (denseIdx < 0) continue;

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

    /// <summary>
    /// Polls all pending events from <paramref name="transport"/>, updating connection lifecycles, processing acknowledgments, and applying client snapshots into <paramref name="world"/>.
    /// </summary>
    public void ProcessTransportEvents(INetTransport transport, EntityWorld world)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(world);

        while (transport.TryPollEvent(out NetTransportEvent ev))
        {
            switch (ev.Kind)
            {
                case NetTransportEventKind.Connected:
                    OnConnected(ev.ConnectionId);
                    break;
                case NetTransportEventKind.Disconnected:
                    OnDisconnected(ev.ConnectionId);
                    break;
                case NetTransportEventKind.Data:
                    try
                    {
                        ProcessIncomingPacket(ev.ConnectionId, ev.Packet.Payload, world);
                    }
                    finally
                    {
                        ev.Packet.Release();
                    }
                    break;
            }
        }
    }

    /// <summary>
    /// Decodes a raw wire packet without throwing exceptions or allocating managed memory.
    /// </summary>
    public bool DecodePacket(ReadOnlySpan<byte> payload, EntityWorld? world = null)
    {
        return DecodePacketInternal(payload, world, connSlot: -1, out _);
    }

    /// <summary>
    /// Executes one server-side SoA poll of all replicated entities against <paramref name="world"/> using an internal monotonic poll counter.
    /// </summary>
    public void PollWorld(EntityWorld world)
    {
        PollWorld(world, new NetTick(++_internalPollTick));
    }

    /// <summary>
    /// Executes one server-side SoA poll of all replicated entities against <paramref name="world"/> for <paramref name="tick"/>, honoring per-entity poll frequency classes and utilizing <see cref="JobScheduler"/> when configured.
    /// </summary>
    public void PollWorld(EntityWorld world, NetTick tick)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (Role != ReplicationRole.Server)
        {
            return;
        }

        _lastServerTick = tick.Value;

        for (int i = _activeObjectCount - 1; i >= 0; i--)
        {
            int netIndex = _activeNetIndices[i];
            if (_slotPendingDestroy[netIndex])
            {
                if (_pendingDestroyRefCount[netIndex] <= 0)
                {
                    ReleaseNetSlot(netIndex);
                }
                continue;
            }

            EntityId entityId = _slotEntities[netIndex];
            if (!entityId.IsValid || !world.IsAlive(entityId))
            {
                StopReplicatingNetIndex(netIndex);
            }
        }

        int count = _activeObjectCount;
        if (count == 0)
        {
            return;
        }

        // Resolve all ECS ComponentTable<T> references on the main thread before dispatching worker threads.
        for (int s = 0; s < _stores.Length; s++)
        {
            _stores[s].PreparePoll(world);
        }

        _pollTickRef = tick;
        try
        {
            JobScheduler? jobs = JobScheduler;
            if (jobs is not null && count >= 512)
            {
                jobs.DispatchParallelFor(count, batchSize: 256, _parallelPollDelegate, adaptiveInlineThreshold: 512);
            }
            else
            {
                ExecuteParallelPollRange(0, count, 0);
            }
        }
        finally
        {
            for (int s = 0; s < _stores.Length; s++)
            {
                _stores[s].EndPoll();
            }
        }
    }

    /// <summary>
    /// Flushes replication work for <paramref name="tick"/>: on a server, polls <paramref name="world"/> and emits delta snapshot packets (optionally in parallel across connections via <see cref="JobScheduler"/>); on a client, emits acknowledgment packets.
    /// </summary>
    public void FlushTick(EntityWorld world, INetTransport transport, NetTick tick)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(transport);

        if (Role == ReplicationRole.Server)
        {
            PollWorld(world, tick);

            _alwaysRelevantCount = 0;
            _ownerOnlyCount = 0;
            if (InterestFilter is not null && (_alwaysRelevantPolicyCount > 0 || _ownerOnlyPolicyCount > 0))
            {
                for (int i = 0; i < _activeObjectCount; i++)
                {
                    int netIndex = _activeNetIndices[i];
                    if (_slotPendingDestroy[netIndex])
                    {
                        continue;
                    }

                    NetInterestPolicy policy = _interestPolicies[netIndex];
                    if (policy == NetInterestPolicy.AlwaysRelevant)
                    {
                        _alwaysRelevantBuffer[_alwaysRelevantCount++] = netIndex;
                    }
                    else if (policy == NetInterestPolicy.OwnerOnly && _entityOwners[netIndex].IsValid)
                    {
                        _ownerOnlyBuffer[_ownerOnlyCount++] = netIndex;
                    }
                }
            }

            int activeConns = 0;
            for (int c = 0; c < _connections.Length; c++)
            {
                if (_connections[c].Active)
                {
                    _activeConnectionSlots[activeConns++] = c;
                }
            }

            if (activeConns == 0)
            {
                return;
            }

            JobScheduler? jobs = JobScheduler;
            if (jobs is not null && activeConns >= 2)
            {
                _parallelWriteTick = tick;
                int batchSize = System.Math.Max(1, System.Math.Min(16, activeConns / System.Math.Max(1, jobs.TotalConcurrency * 2)));
                jobs.DispatchParallelFor(activeConns, batchSize: batchSize, _parallelWriteDelegate, adaptiveInlineThreshold: 2);

                for (int i = 0; i < activeConns; i++)
                {
                    ConnectionState conn = _connections[_activeConnectionSlots[i]];
                    for (int p = 0; p < conn.PreparedPacketCount; p++)
                    {
                        int len = conn.PreparedPacketLengths[p];
                        if (len > 0 && transport.TrySend(conn.ConnectionId, NetChannelKind.Unreliable, conn.PreparedBuffers[p].AsSpan(0, len)))
                        {
                            PacketsSent++;
                            TotalBytesSent += len;
                        }
                    }
                    conn.PreparedPacketCount = 0;
                }
            }
            else
            {
                for (int i = 0; i < activeConns; i++)
                {
                    int c = _activeConnectionSlots[i];
                    WriteServerPacketsForConnection(c, _connections[c], transport, tick, deferSend: false);
                }
            }
        }
        else
        {
            ConnectionState clientConn = _connections[0];
            if (clientConn.Active && clientConn.NeedsAckSend)
            {
                SendClientAckPacket(clientConn, transport, tick);
            }
        }
    }

    private void ExecuteParallelPollRange(int start, int end, int workerIndex)
    {
        _ = workerIndex;
        uint tickVal = _pollTickRef.Value;
        bool hasCustomFreq = _hasCustomPollFrequency;
        int storeCount = _stores.Length;

        for (int s = 0; s < storeCount; s++)
        {
            _stores[s].PollRange(
                _activeNetIndices,
                _slotEntities,
                _slotPendingDestroy,
                _pollFrequency,
                _lastPolledTick,
                _hasPolledOnce,
                hasCustomFreq,
                tickVal,
                start,
                end);
        }

        if (!hasCustomFreq)
        {
            return;
        }

        for (int i = start; i < end; i++)
        {
            int netIndex = _activeNetIndices[i];
            if (_slotPendingDestroy[netIndex])
            {
                continue;
            }

            int freq = _pollFrequency[netIndex];
            if (freq > 1 && _hasPolledOnce[netIndex] && unchecked(tickVal - _lastPolledTick[netIndex]) < (uint)freq)
            {
                continue;
            }

            _lastPolledTick[netIndex] = tickVal;
            _hasPolledOnce[netIndex] = true;
        }
    }

    private void ExecuteParallelWriteRange(int start, int end, int workerIndex)
    {
        _ = workerIndex;
        NetTick tick = _parallelWriteTick;
        for (int i = start; i < end; i++)
        {
            int c = _activeConnectionSlots[i];
            WriteServerPacketsForConnection(c, _connections[c], transport: null, tick, deferSend: true);
        }
    }

    private void OnConnected(NetConnectionId connectionId)
    {
        if (!connectionId.IsValid) return;

        int slot = FindConnectionSlot(connectionId);
        if (slot >= 0) return;

        if (Role == ReplicationRole.Client)
        {
            slot = 0;
        }
        else
        {
            for (int i = 0; i < _connections.Length; i++)
            {
                if (!_connections[i].Active)
                {
                    slot = i;
                    break;
                }
            }
        }

        if (slot < 0) return;

        ConnectionState conn = _connections[slot];
        conn.Reset(connectionId);

        for (int s = 0; s < _stores.Length; s++)
        {
            _stores[s].ClearConnection(slot);
        }

        InterestFilter?.ClearConnection(slot);
        PriorityAccumulator?.ClearConnection(slot);

        if (Role == ReplicationRole.Server && InterestFilter is null)
        {
            int limit = System.Math.Min(_activeObjectCount, conn.Objects.Capacity);
            for (int i = 0; i < limit; i++)
            {
                int netIndex = _activeNetIndices[i];
                if (_slotPendingDestroy[netIndex]) continue;
                if (conn.Objects.TryGetOrAdd(netIndex, conn.RelevantMarkFrame, ObjWaitOnCreateAck, out int denseIdx, out _))
                {
                    conn.Objects.ObjectState[denseIdx] = ObjWaitOnCreateAck;
                    conn.Objects.ObjectInFlightCount[denseIdx] = 0;
                    conn.Objects.StateEnteredTick[denseIdx] = _lastServerTick;
                    conn.Objects.SetAllComponentsDirty(denseIdx, _stores);
                }
            }
        }
    }

    private void OnDisconnected(NetConnectionId connectionId)
    {
        int slot = FindConnectionSlot(connectionId);
        if (slot < 0) return;

        ConnectionState conn = _connections[slot];
        if (Role == ReplicationRole.Server)
        {
            for (int d = 0; d < conn.Objects.Count; d++)
            {
                int netIndex = conn.Objects.NetIndices[d];
                if (_slotPendingDestroy[netIndex] && conn.Objects.ObjectState[d] == ObjWaitOnDestroyAck)
                {
                    if (--_pendingDestroyRefCount[netIndex] <= 0)
                    {
                        _pendingDestroyRefCount[netIndex] = 0;
                        ReleaseNetSlot(netIndex);
                    }
                }
            }
        }

        conn.Clear();
        for (int s = 0; s < _stores.Length; s++)
        {
            _stores[s].ClearConnection(slot);
        }

        InterestFilter?.ClearConnection(slot);
        PriorityAccumulator?.ClearConnection(slot);
    }

    private void ProcessIncomingPacket(NetConnectionId connectionId, ReadOnlySpan<byte> payload, EntityWorld world)
    {
        int connSlot = FindConnectionSlot(connectionId);
        if (connSlot < 0)
        {
            OnConnected(connectionId);
            connSlot = FindConnectionSlot(connectionId);
            if (connSlot < 0)
            {
                PacketsDropped++;
                return;
            }
        }

        if (!DecodePacketInternal(payload, Role == ReplicationRole.Client ? world : null, connSlot, out NetPacketHeader header))
        {
            return;
        }

        ConnectionState conn = _connections[connSlot];
        UpdateRemoteAckWindow(conn, header.Sequence);
        conn.NeedsAckSend = true;

        if (Role == ReplicationRole.Server)
        {
            ProcessServerAcks(connSlot, conn, header.Ack, header.AckBits);
        }
    }

    private bool DecodePacketInternal(
        ReadOnlySpan<byte> payload,
        EntityWorld? world,
        int connSlot,
        out NetPacketHeader header)
    {
        var reader = new NetBitReader(payload);
        if (!NetPacketHeader.TryRead(ref reader, out header) ||
            header.ProtocolHash != Registry.ProtocolHash)
        {
            PacketsDropped++;
            return false;
        }

        if ((header.Flags & FlagHasReplicationData) != 0)
        {
            int storeCount = _stores.Length;
            while (true)
            {
                if (!reader.TryReadBits(2, out ulong opBits))
                {
                    PacketsDropped++;
                    return false;
                }

                byte op = (byte)opBits;
                if (op == OpEnd)
                {
                    break;
                }

                if (!reader.TryReadUInt32(out uint rawNetId))
                {
                    PacketsDropped++;
                    return false;
                }

                NetEntityId netId = NetEntityId.FromRawValue(rawNetId);
                if (!netId.IsValid || netId.Index >= _maxNetEntities)
                {
                    PacketsDropped++;
                    return false;
                }

                if (op == OpDestroy)
                {
                    if (world is not null)
                    {
                        byte prevTomb = _clientDestroyedGen[netId.Index];
                        if (prevTomb == 0 || !IsGenerationAtOrBefore(netId.Generation, prevTomb))
                        {
                            _clientDestroyedGen[netId.Index] = netId.Generation;
                            _clientDestroyedTick[netId.Index] = header.Tick;
                        }
                        else if (prevTomb == netId.Generation &&
                                 new NetTick(header.Tick).IsNewerThan(new NetTick(_clientDestroyedTick[netId.Index])))
                        {
                            _clientDestroyedTick[netId.Index] = header.Tick;
                        }

                        if (EntityMap.TryGetEntity(netId, out EntityId existingLocal))
                        {
                            EntityMap.Unbind(netId);
                            world.Despawn(existingLocal);
                            ClearClientFieldOrderForNetIndex(netId.Index);
                        }
                    }
                    continue;
                }

                ulong compMask = 0;
                if (storeCount > 0 && !reader.TryReadBits(storeCount, out compMask))
                {
                    PacketsDropped++;
                    return false;
                }

                bool isCreate = op == OpCreate;
                EntityId targetEntity = EntityId.Invalid;
                bool applyToWorld = false;
                bool spawnedNew = false;

                if (world is not null)
                {
                    byte tomb = _clientDestroyedGen[netId.Index];
                    bool rejectedByTombstone = tomb != 0 && IsGenerationAtOrBefore(netId.Generation, tomb);

                    if (rejectedByTombstone &&
                        isCreate &&
                        netId.Generation == tomb &&
                        new NetTick(header.Tick).IsNewerThan(new NetTick(_clientDestroyedTick[netId.Index])))
                    {
                        // Legitimate scope re-entry of a still-alive entity at a strictly newer server tick.
                        rejectedByTombstone = false;
                        _clientDestroyedGen[netId.Index] = 0;
                    }

                    if (!rejectedByTombstone)
                    {
                        if (isCreate)
                        {
                            if (!EntityMap.TryGetEntity(netId, out targetEntity) || !world.IsAlive(targetEntity))
                            {
                                if (world.Registry.ActiveCount >= world.Registry.Capacity)
                                {
                                    PacketsDropped++;
                                    return false;
                                }

                                Entity spawned = world.Spawn();
                                targetEntity = spawned.Id;
                                spawnedNew = true;
                                if (!EntityMap.TryBind(netId, targetEntity, out EntityId evictedByNetSlot, out EntityId evictedByEntitySlot))
                                {
                                    world.Despawn(targetEntity);
                                    PacketsDropped++;
                                    return false;
                                }

                                if (evictedByNetSlot.IsValid && evictedByNetSlot != targetEntity && world.IsAlive(evictedByNetSlot))
                                {
                                    world.Despawn(evictedByNetSlot);
                                }

                                if (evictedByEntitySlot.IsValid && evictedByEntitySlot != targetEntity && world.IsAlive(evictedByEntitySlot))
                                {
                                    world.Despawn(evictedByEntitySlot);
                                }

                                ClearClientFieldOrderForNetIndex(netId.Index);
                            }

                            applyToWorld = true;
                        }
                        else if (EntityMap.TryGetEntity(netId, out targetEntity) && world.IsAlive(targetEntity))
                        {
                            applyToWorld = true;
                        }
                    }
                }

                for (int s = 0; s < storeCount; s++)
                {
                    if ((compMask & (1UL << s)) == 0) continue;
                    if (!_stores[s].TryReadAndApply(
                            ref reader,
                            applyToWorld ? world : null,
                            targetEntity,
                            netId.Index,
                            isCreate,
                            header.Tick,
                            header.Sequence))
                    {
                        if (spawnedNew && world is not null)
                        {
                            EntityMap.Unbind(netId);
                            if (world.IsAlive(targetEntity))
                            {
                                world.Despawn(targetEntity);
                            }
                        }

                        PacketsDropped++;
                        return false;
                    }
                }
            }
        }

        if (reader.HasError)
        {
            PacketsDropped++;
            return false;
        }

        _ = connSlot;
        PacketsReceived++;
        return true;
    }

    private void WriteServerPacketsForConnection(
        int connSlot,
        ConnectionState conn,
        INetTransport? transport,
        NetTick tick,
        bool deferSend)
    {
        ExpireTimedOutPackets(connSlot, conn, tick);

        int storeCount = _stores.Length;
        int totalActiveObjects = _activeObjectCount;
        if (totalActiveObjects == 0 && conn.Objects.Count == 0)
        {
            return;
        }

        SpatialInterestFilter? filter = InterestFilter;
        NetPriorityAccumulator? prioritizer = PriorityAccumulator;

        int candidateCount;
        if (filter is not null)
        {
            uint markFrame = ++conn.RelevantMarkFrame;
            if (markFrame == 0)
            {
                markFrame = ++conn.RelevantMarkFrame;
            }

            int rawCount = filter.GatherRelevantObjects(
                connSlot,
                in conn.View,
                conn.ScratchRelevant.AsSpan(0, conn.Objects.Capacity),
                _alwaysRelevantBuffer.AsSpan(0, _alwaysRelevantCount));

            // B1: Enforce OwnerOnly and TeamMask policies on all gathered candidates.
            candidateCount = 0;
            for (int i = 0; i < rawCount; i++)
            {
                int netIndex = conn.ScratchRelevant[i];
                if (!_slotActive[netIndex] || _slotPendingDestroy[netIndex])
                {
                    continue;
                }

                NetInterestPolicy policy = _interestPolicies[netIndex];
                if (policy == NetInterestPolicy.OwnerOnly)
                {
                    if (!_entityOwners[netIndex].IsValid || _entityOwners[netIndex] != conn.ConnectionId)
                    {
                        continue;
                    }
                }
                else if (policy == NetInterestPolicy.TeamMask)
                {
                    if ((conn.View.TeamMask & _entityTeamMasks[netIndex]) == 0u)
                    {
                        continue;
                    }
                }

                conn.ScratchRelevant[candidateCount++] = netIndex;
            }

            // B1: Ensure OwnerOnly entities owned by this connection are included even outside spatial radius.
            for (int i = 0; i < _ownerOnlyCount && candidateCount < conn.ScratchRelevant.Length; i++)
            {
                int netIndex = _ownerOnlyBuffer[i];
                if (_entityOwners[netIndex] != conn.ConnectionId)
                {
                    continue;
                }

                bool alreadyPresent = false;
                for (int j = 0; j < candidateCount; j++)
                {
                    if (conn.ScratchRelevant[j] == netIndex)
                    {
                        alreadyPresent = true;
                        break;
                    }
                }

                if (!alreadyPresent)
                {
                    conn.ScratchRelevant[candidateCount++] = netIndex;
                }
            }

            // Pass 1: Stamp already-tracked relevant objects so Pass 2 preserves them and frees out-of-scope slots FIRST.
            for (int i = 0; i < candidateCount; i++)
            {
                int netIndex = conn.ScratchRelevant[i];
                int denseIdx = conn.Objects.FindDenseIndex(netIndex);
                if (denseIdx >= 0)
                {
                    conn.Objects.LastRelevantFrame[denseIdx] = markFrame;
                    byte existingState = conn.Objects.ObjectState[denseIdx];
                    if (existingState == ObjWaitOnDestroyAck)
                    {
                        if (conn.Objects.ObjectInFlightCount[denseIdx] == 0)
                        {
                            // Re-enter via OpCreate so a client that already processed a timed-out OpDestroy
                            // cleanly respawns the entity (and a client that still has it safely updates it).
                            conn.Objects.ObjectState[denseIdx] = ObjWaitOnCreateAck;
                            conn.Objects.StateEnteredTick[denseIdx] = tick.Value;
                            conn.Objects.SetAllComponentsDirty(denseIdx, _stores);
                        }
                    }
                    else
                    {
                        SyncObjectDirtyFromStoreVersions(conn, denseIdx, netIndex, storeCount, tick.Value);
                    }
                }
            }

            // Pass 2: Sweep out-of-scope tracked objects BEFORE inserting new ones, avoiding table thrashing under churn.
            int existingCandidateCount = candidateCount;
            for (int d = conn.Objects.Count - 1; d >= 0; d--)
            {
                int objNetIdx = conn.Objects.NetIndices[d];
                byte st = conn.Objects.ObjectState[d];

                if (conn.Objects.LastRelevantFrame[d] != markFrame)
                {
                    if (st == ObjWaitOnCreateAck)
                    {
                        if (conn.Objects.ObjectInFlightCount[d] == 0)
                        {
                            conn.Objects.RemoveAtDense(d);
                            prioritizer?.Remove(connSlot, objNetIdx);
                            continue;
                        }

                        conn.Objects.ObjectState[d] = ObjWaitOnDestroyAck;
                        conn.Objects.StateEnteredTick[d] = tick.Value;
                        st = ObjWaitOnDestroyAck;
                    }
                    else if (st == ObjCreated)
                    {
                        conn.Objects.ObjectState[d] = ObjWaitOnDestroyAck;
                        conn.Objects.StateEnteredTick[d] = tick.Value;
                        st = ObjWaitOnDestroyAck;
                    }
                }

                if (st == ObjWaitOnDestroyAck && conn.Objects.LastRelevantFrame[d] != markFrame && candidateCount < conn.ScratchRelevant.Length)
                {
                    conn.ScratchRelevant[candidateCount++] = objNetIdx;
                }
            }

            // Pass 3: Add newly relevant objects into freed sparse table slots.
            for (int i = 0; i < existingCandidateCount; i++)
            {
                int netIndex = conn.ScratchRelevant[i];
                if (conn.Objects.FindDenseIndex(netIndex) >= 0)
                {
                    continue;
                }

                if (conn.Objects.TryGetOrAdd(netIndex, markFrame, ObjWaitOnCreateAck, out int denseIdx, out _))
                {
                    conn.Objects.LastRelevantFrame[denseIdx] = markFrame;
                    conn.Objects.ObjectState[denseIdx] = ObjWaitOnCreateAck;
                    conn.Objects.ObjectInFlightCount[denseIdx] = 0;
                    conn.Objects.StateEnteredTick[denseIdx] = tick.Value;
                    conn.Objects.SetAllComponentsDirty(denseIdx, _stores);
                }
            }
        }
        else
        {
            candidateCount = conn.Objects.Count;
            for (int i = 0; i < candidateCount; i++)
            {
                int netIndex = conn.Objects.NetIndices[i];
                conn.ScratchRelevant[i] = netIndex;
                SyncObjectDirtyFromStoreVersions(conn, i, netIndex, storeCount, tick.Value);
            }
        }

        int effectiveBitBudget = conn.BitBudgetPerTick > 0
            ? System.Math.Min(conn.BitBudgetPerTick, PacketBufferPool.SafePayloadBudget * 8)
            : PacketBufferPool.SafePayloadBudget * 8;

        int writeListCount;
        int[] writeList;
        if (prioritizer is not null && candidateCount > 0)
        {
            float viewX = conn.View.ViewX;
            float viewZ = conn.View.ViewZ;
            float viewRadiusSq = conn.View.ViewRadius * conn.View.ViewRadius;
            int dirtyCount = 0;

            for (int i = 0; i < candidateCount; i++)
            {
                int netIndex = conn.ScratchRelevant[i];
                int denseIdx = conn.Objects.FindDenseIndex(netIndex);
                if (denseIdx < 0 || !NeedsObjectWrite(conn, denseIdx, storeCount))
                {
                    continue;
                }

                float distSq = 0f;
                if (filter is not null && filter.Grid.TryGetPosition(netIndex, out float ox, out float oz))
                {
                    float dx = ox - viewX;
                    float dz = oz - viewZ;
                    distSq = (dx * dx) + (dz * dz);
                }

                bool isDestroy = conn.Objects.ObjectState[denseIdx] == ObjWaitOnDestroyAck;
                bool isOwner = _entityOwners[netIndex].IsValid && _entityOwners[netIndex] == conn.ConnectionId;
                float basePrio = isDestroy ? 1000f : _entityBasePriorities[netIndex];
                prioritizer.Accumulate(connSlot, netIndex, basePrio, isDestroy ? 0f : distSq, viewRadiusSq, isOwner);
                conn.ScratchDirty[dirtyCount++] = netIndex;
            }

            int desiredK = System.Math.Min(dirtyCount, System.Math.Max(16, effectiveBitBudget / 48));
            writeListCount = prioritizer.SelectTopK(connSlot, conn.ScratchDirty.AsSpan(0, dirtyCount), conn.ScratchSelected, desiredK);
            writeList = conn.ScratchSelected;
        }
        else
        {
            writeListCount = candidateCount;
            writeList = conn.ScratchRelevant;
        }

        if (writeListCount == 0)
        {
            return;
        }

        int maxPackets = deferSend
            ? System.Math.Min(MaxPacketsPerTick, conn.PreparedBuffers.Length)
            : MaxPacketsPerTick;

        int packetsWritten = 0;
        int scannedTotal = 0;
        int cursor = prioritizer is not null ? 0 : (conn.ObjectCursor % writeListCount);
        conn.PreparedPacketCount = 0;

        while (packetsWritten < maxPackets && scannedTotal < writeListCount)
        {
            long nextPacketSeq = conn.NextPacketSeq;
            ushort seq = unchecked((ushort)nextPacketSeq);
            int sentPacketSlot = (int)(nextPacketSeq & _sentPacketRingMask);
            if (conn.SentPackets[sentPacketSlot].Active)
            {
                MarkPacketLost(connSlot, conn, ref conn.SentPackets[sentPacketSlot]);
                conn.ForcedRingLossCount++;
            }

            while ((conn.SentRecordHead - conn.SentRecordTail) > _sentRecordRingCapacity - MaxRecordsPerPacket &&
                   conn.OldestUnreclaimedPacketSeq < conn.NextPacketSeq)
            {
                int oldestSlot = (int)(conn.OldestUnreclaimedPacketSeq & _sentPacketRingMask);
                if (conn.SentPackets[oldestSlot].Active)
                {
                    MarkPacketLost(connSlot, conn, ref conn.SentPackets[oldestSlot]);
                    conn.ForcedRingLossCount++;
                }
                else
                {
                    ReclaimSentRecordTail(conn);
                }
            }

            byte[] packetBuf = deferSend ? conn.PreparedBuffers[packetsWritten] : conn.PreparedBuffers[0];
            var writer = new NetBitWriter(packetBuf);
            var header = new NetPacketHeader(
                Registry.ProtocolHash,
                seq,
                conn.RemoteSequence,
                conn.RemoteAckBits,
                tick.Value,
                FlagHasReplicationData);
            header.Write(ref writer);

            long recordStart = conn.SentRecordHead;
            int recordCount = 0;
            int maxObjectsInPacket = 0;

            while (scannedTotal < writeListCount)
            {
                if ((recordStart + recordCount - conn.SentRecordTail) >= _sentRecordRingCapacity)
                {
                    break;
                }

                if (cursor >= writeListCount)
                {
                    cursor = 0;
                }

                int netIndex = writeList[cursor];
                int denseIdx = conn.Objects.FindDenseIndex(netIndex);
                if (denseIdx < 0)
                {
                    cursor++;
                    scannedTotal++;
                    continue;
                }

                byte objState = conn.Objects.ObjectState[denseIdx];
                if (objState == ObjInvalid)
                {
                    cursor++;
                    scannedTotal++;
                    continue;
                }

                bool needsWrite = false;
                byte op = OpEnd;
                ulong compMaskToSend = 0;
                int maskBase = denseIdx * System.Math.Max(1, storeCount);

                if (objState == ObjWaitOnCreateAck)
                {
                    if (conn.Objects.ObjectInFlightCount[denseIdx] == 0)
                    {
                        needsWrite = true;
                        op = OpCreate;
                        compMaskToSend = storeCount == 0 ? 0UL : (storeCount == 64 ? ulong.MaxValue : (1UL << storeCount) - 1UL);
                    }
                }
                else if (objState == ObjWaitOnDestroyAck)
                {
                    if (conn.Objects.ObjectInFlightCount[denseIdx] == 0)
                    {
                        needsWrite = true;
                        op = OpDestroy;
                    }
                }
                else if (objState == ObjCreated)
                {
                    for (int s = 0; s < storeCount; s++)
                    {
                        if (conn.Objects.PendingDirtyMask[maskBase + s] != 0UL)
                        {
                            compMaskToSend |= 1UL << s;
                        }
                    }

                    if (compMaskToSend != 0UL)
                    {
                        needsWrite = true;
                        op = OpUpdate;
                    }
                }

                if (!needsWrite)
                {
                    cursor++;
                    scannedTotal++;
                    continue;
                }

                NetBitWriterMark mark = writer.Mark();
                int snapshotSlot = (int)((recordStart + recordCount) & _sentRecordRingMask);

                writer.WriteBits(op, 2);
                writer.WriteUInt32(_slotNetIds[netIndex].RawValue);

                if (op is OpCreate or OpUpdate)
                {
                    if (storeCount > 0)
                    {
                        writer.WriteBits(compMaskToSend, storeCount);
                    }

                    for (int s = 0; s < storeCount; s++)
                    {
                        if ((compMaskToSend & (1UL << s)) == 0) continue;
                        ulong changeMask = op == OpCreate
                            ? _stores[s].FullFieldMask
                            : conn.Objects.PendingDirtyMask[maskBase + s];
                        ulong sentFieldMask = _stores[s].WriteComponent(
                            ref writer,
                            connSlot,
                            netIndex,
                            op == OpCreate,
                            changeMask,
                            snapshotSlot);
                        conn.SentFieldMasks[(snapshotSlot * System.Math.Max(1, storeCount)) + s] = sentFieldMask;
                    }
                }

                if (writer.Overflowed || writer.BitPosition + 2 > effectiveBitBudget || writer.RemainingBits < 2)
                {
                    writer.Rewind(mark);
                    if (maxObjectsInPacket == 0)
                    {
                        cursor++;
                        scannedTotal++;
                    }
                    break;
                }

                conn.SentRecords[snapshotSlot] = new SentObjectRecord(
                    seq,
                    netIndex,
                    _slotNetIds[netIndex].Generation,
                    op,
                    (uint)compMaskToSend,
                    snapshotSlot);
                recordCount++;
                maxObjectsInPacket++;
                conn.Objects.ObjectInFlightCount[denseIdx]++;

                if (op is OpUpdate or OpCreate)
                {
                    for (int s = 0; s < storeCount; s++)
                    {
                        if ((compMaskToSend & (1UL << s)) != 0)
                        {
                            conn.Objects.PendingDirtyMask[maskBase + s] = 0UL;
                        }
                    }

                    conn.Objects.DirtySinceTick[denseIdx] = 0;
                }

                prioritizer?.ResetPriority(connSlot, netIndex);

                cursor++;
                scannedTotal++;
            }

            if (recordCount == 0)
            {
                break;
            }

            writer.WriteBits(OpEnd, 2);
            int byteLength = writer.Flush();

            conn.NextPacketSeq = nextPacketSeq + 1;
            conn.LocalSequence = seq;
            conn.SentRecordHead = recordStart + recordCount;
            conn.SentPackets[sentPacketSlot] = new SentPacketRecord(
                active: true,
                sequence: seq,
                sentAtTick: tick.Value,
                recordStart: recordStart,
                recordCount: recordCount);

            if (deferSend)
            {
                conn.PreparedPacketLengths[packetsWritten] = byteLength;
                conn.PreparedPacketCount = packetsWritten + 1;
            }
            else if (transport is not null &&
                     transport.TrySend(conn.ConnectionId, NetChannelKind.Unreliable, packetBuf.AsSpan(0, byteLength)))
            {
                PacketsSent++;
                TotalBytesSent += byteLength;
            }

            packetsWritten++;
            if (conn.BitBudgetPerTick > 0)
            {
                break;
            }
        }

        if (scannedTotal < writeListCount)
        {
            uint threshold = (uint)_starvationThresholdTicks;
            int remCursor = cursor;
            for (int rem = scannedTotal; rem < writeListCount; rem++)
            {
                if (remCursor >= writeListCount)
                {
                    remCursor = 0;
                }

                int skippedNetIndex = writeList[remCursor++];
                int skippedDense = conn.Objects.FindDenseIndex(skippedNetIndex);
                if (skippedDense >= 0)
                {
                    uint dirtySince = conn.Objects.DirtySinceTick[skippedDense];
                    if (dirtySince != 0u && unchecked(tick.Value - dirtySince) > threshold)
                    {
                        conn.StarvedObjectEvents++;
                        conn.Objects.DirtySinceTick[skippedDense] = tick.Value;
                    }
                }
            }
        }

        if (prioritizer is null)
        {
            conn.ObjectCursor = cursor;
        }
    }

    private void SyncObjectDirtyFromStoreVersions(ConnectionState conn, int denseIdx, int netIndex, int storeCount, uint currentTick)
    {
        byte state = conn.Objects.ObjectState[denseIdx];
        if (state is not (ObjCreated or ObjWaitOnCreateAck))
        {
            return;
        }

        int baseIdx = denseIdx * System.Math.Max(1, storeCount);
        bool anyDirty = false;
        for (int s = 0; s < storeCount; s++)
        {
            uint storeVer = _stores[s].GetCurrentVersion(netIndex);
            if (storeVer != conn.Objects.LastSeenVersion[baseIdx + s])
            {
                conn.Objects.LastSeenVersion[baseIdx + s] = storeVer;
                ulong diff = _stores[s].ComputeMaskAgainstAckedBaseline(conn.SlotIndex, netIndex);
                if (diff != 0UL || storeVer == 0u)
                {
                    conn.Objects.PendingDirtyMask[baseIdx + s] |= diff != 0UL ? diff : _stores[s].FullFieldMask;
                    anyDirty = true;
                }
            }
        }

        if (anyDirty && conn.Objects.DirtySinceTick[denseIdx] == 0u)
        {
            conn.Objects.DirtySinceTick[denseIdx] = currentTick == 0u ? 1u : currentTick;
        }
    }

    private static bool NeedsObjectWrite(ConnectionState conn, int denseIdx, int storeCount)
    {
        byte state = conn.Objects.ObjectState[denseIdx];
        if (state is ObjWaitOnCreateAck or ObjWaitOnDestroyAck)
        {
            return conn.Objects.ObjectInFlightCount[denseIdx] == 0;
        }

        if (state == ObjCreated)
        {
            int maskBase = denseIdx * System.Math.Max(1, storeCount);
            for (int s = 0; s < storeCount; s++)
            {
                if (conn.Objects.PendingDirtyMask[maskBase + s] != 0UL)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private void SendClientAckPacket(ConnectionState conn, INetTransport transport, NetTick tick)
    {
        ushort seq = ++conn.LocalSequence;
        byte[] buf = conn.PreparedBuffers[0];
        var writer = new NetBitWriter(buf);
        var header = new NetPacketHeader(
            Registry.ProtocolHash,
            seq,
            conn.RemoteSequence,
            conn.RemoteAckBits,
            tick.Value,
            FlagAckOnly);
        header.Write(ref writer);
        int byteLength = writer.Flush();

        if (transport.TrySend(conn.ConnectionId, NetChannelKind.Control, buf.AsSpan(0, byteLength)))
        {
            PacketsSent++;
            TotalBytesSent += byteLength;
            conn.NeedsAckSend = false;
        }
    }

    private void ProcessServerAcks(int connSlot, ConnectionState conn, ushort ack, uint ackBits)
    {
        for (long seq = conn.OldestUnreclaimedPacketSeq; seq < conn.NextPacketSeq; seq++)
        {
            int slot = (int)(seq & _sentPacketRingMask);
            ref SentPacketRecord rec = ref conn.SentPackets[slot];
            if (!rec.Active) continue;

            int diff = SequenceDiff(ack, rec.Sequence);
            if (diff == 0 || (diff > 0 && diff <= 32 && (ackBits & (1u << (diff - 1))) != 0))
            {
                AckPacket(connSlot, conn, ref rec);
            }
            else if (diff > 32)
            {
                MarkPacketLost(connSlot, conn, ref rec);
            }
        }
    }

    private void ExpireTimedOutPackets(int connSlot, ConnectionState conn, NetTick currentTick)
    {
        for (long seq = conn.OldestUnreclaimedPacketSeq; seq < conn.NextPacketSeq; seq++)
        {
            int slot = (int)(seq & _sentPacketRingMask);
            ref SentPacketRecord rec = ref conn.SentPackets[slot];
            if (!rec.Active) continue;

            if (currentTick.Difference(new NetTick(rec.SentAtTick)) >= ResendTimeoutTicks)
            {
                MarkPacketLost(connSlot, conn, ref rec);
            }
        }
    }

    private void AckPacket(int connSlot, ConnectionState conn, ref SentPacketRecord rec)
    {
        rec.Active = false;
        int storeCount = _stores.Length;
        int stride = System.Math.Max(1, storeCount);

        for (int r = 0; r < rec.RecordCount; r++)
        {
            SentObjectRecord objRec = conn.SentRecords[(int)((rec.RecordStart + r) & _sentRecordRingMask)];
            if (objRec.Sequence != rec.Sequence)
            {
                continue;
            }

            int netIndex = objRec.NetIndex;
            if (!_slotActive[netIndex] || _slotNetIds[netIndex].Generation != objRec.Generation)
            {
                continue;
            }

            int denseIdx = conn.Objects.FindDenseIndex(netIndex);
            if (denseIdx < 0)
            {
                continue;
            }

            if (conn.Objects.ObjectInFlightCount[denseIdx] > 0)
            {
                conn.Objects.ObjectInFlightCount[denseIdx]--;
            }

            if (objRec.Op == OpDestroy)
            {
                if (conn.Objects.ObjectState[denseIdx] == ObjWaitOnDestroyAck)
                {
                    long latency = System.Math.Max(0L, (long)unchecked(_lastServerTick - conn.Objects.StateEnteredTick[denseIdx]));
                    _destroyAckCount++;
                    _totalDestroyLatencyTicks += latency;
                    if (latency > _maxDestroyLatencyTicks)
                    {
                        _maxDestroyLatencyTicks = latency;
                    }

                    conn.Objects.RemoveAtDense(denseIdx);
                    PriorityAccumulator?.Remove(connSlot, netIndex);
                    if (_slotPendingDestroy[netIndex])
                    {
                        if (--_pendingDestroyRefCount[netIndex] <= 0)
                        {
                            _pendingDestroyRefCount[netIndex] = 0;
                            ReleaseNetSlot(netIndex);
                        }
                    }
                }
                continue;
            }

            if (objRec.Op == OpCreate && conn.Objects.ObjectState[denseIdx] == ObjWaitOnCreateAck)
            {
                long latency = System.Math.Max(0L, (long)unchecked(_lastServerTick - conn.Objects.StateEnteredTick[denseIdx]));
                _spawnAckCount++;
                _totalSpawnLatencyTicks += latency;
                if (latency > _maxSpawnLatencyTicks)
                {
                    _maxSpawnLatencyTicks = latency;
                }

                conn.Objects.ObjectState[denseIdx] = ObjCreated;
            }

            for (int s = 0; s < storeCount; s++)
            {
                if ((objRec.ComponentMask & (1u << s)) != 0)
                {
                    ulong sentFieldMask = conn.SentFieldMasks[(objRec.SnapshotSlot * stride) + s];
                    _stores[s].PromoteBaselineFromSent(connSlot, netIndex, objRec.SnapshotSlot, sentFieldMask);
                }
            }
        }

        ReclaimSentRecordTail(conn);
    }

    private void MarkPacketLost(int connSlot, ConnectionState conn, ref SentPacketRecord rec)
    {
        _ = connSlot;
        rec.Active = false;
        int storeCount = _stores.Length;
        int stride = System.Math.Max(1, storeCount);

        for (int r = 0; r < rec.RecordCount; r++)
        {
            SentObjectRecord objRec = conn.SentRecords[(int)((rec.RecordStart + r) & _sentRecordRingMask)];
            if (objRec.Sequence != rec.Sequence)
            {
                continue;
            }

            int netIndex = objRec.NetIndex;
            if (!_slotActive[netIndex] || _slotNetIds[netIndex].Generation != objRec.Generation)
            {
                continue;
            }

            int denseIdx = conn.Objects.FindDenseIndex(netIndex);
            if (denseIdx < 0)
            {
                continue;
            }

            if (conn.Objects.ObjectInFlightCount[denseIdx] > 0)
            {
                conn.Objects.ObjectInFlightCount[denseIdx]--;
            }

            if (objRec.Op == OpUpdate && conn.Objects.ObjectState[denseIdx] == ObjCreated)
            {
                int maskBase = denseIdx * stride;
                for (int s = 0; s < storeCount; s++)
                {
                    if ((objRec.ComponentMask & (1u << s)) != 0)
                    {
                        conn.Objects.PendingDirtyMask[maskBase + s] |=
                            conn.SentFieldMasks[(objRec.SnapshotSlot * stride) + s];
                    }
                }
            }
        }

        ReclaimSentRecordTail(conn);
    }

    private void ReclaimSentRecordTail(ConnectionState conn)
    {
        while (conn.OldestUnreclaimedPacketSeq < conn.NextPacketSeq)
        {
            int slot = (int)(conn.OldestUnreclaimedPacketSeq & _sentPacketRingMask);
            if (conn.SentPackets[slot].Active)
            {
                break;
            }
            conn.OldestUnreclaimedPacketSeq++;
        }

        if (conn.OldestUnreclaimedPacketSeq < conn.NextPacketSeq)
        {
            int oldestSlot = (int)(conn.OldestUnreclaimedPacketSeq & _sentPacketRingMask);
            conn.SentRecordTail = conn.SentPackets[oldestSlot].RecordStart;
        }
        else
        {
            conn.SentRecordTail = conn.SentRecordHead;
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
        if (!_slotActive[netIndex]) return;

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
        if (nextGen == 0) nextGen = 1;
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
        public readonly byte[][] PreparedBuffers;
        public readonly int[] PreparedPacketLengths;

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
            PreparedBuffers = new byte[maxPreparedPackets][];
            PreparedPacketLengths = new int[maxPreparedPackets];
            for (int i = 0; i < maxPreparedPackets; i++)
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
