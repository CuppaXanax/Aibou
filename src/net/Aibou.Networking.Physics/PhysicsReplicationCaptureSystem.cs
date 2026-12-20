using Aibou.Physics;
using Aibou.World;

namespace Aibou.Networking.Physics;

/// <summary>
/// Server-side <see cref="TickPhase.FixedPhysics"/> system that captures dynamic rigid-body poses, velocities, and sleep states in a single batched <see cref="IPhysicsWorld3D.ReadBodyStates"/> call into <see cref="NetBodyState"/> components (run after <see cref="Physics3DSyncSystem"/>).
/// </summary>
public sealed class PhysicsReplicationCaptureSystem : IWorldSystem
{
    private readonly IPhysicsWorld3D _physics;
    private readonly NetBodyStateSerializer? _serializer;

    private PhysicsBodyHandle[] _handles = new PhysicsBodyHandle[64];
    private BodyState[] _states = new BodyState[64];
    private EntityId[] _entities = new EntityId[64];

    /// <summary>
    /// Initializes a new instance of the <see cref="PhysicsReplicationCaptureSystem"/> class.
    /// </summary>
    /// <param name="physics">The authoritative 3D physics world.</param>
    /// <param name="serializer">Optional serializer used when <paramref name="quantizeOnServer"/> is enabled.</param>
    /// <param name="quantizeOnServer">When <see langword="true"/>, writes quantized states back into server physics bodies so server and clients extrapolate identically.</param>
    public PhysicsReplicationCaptureSystem(
        IPhysicsWorld3D physics,
        NetBodyStateSerializer? serializer = null,
        bool quantizeOnServer = false)
    {
        ArgumentNullException.ThrowIfNull(physics);
        _physics = physics;
        _serializer = serializer ?? (quantizeOnServer ? new NetBodyStateSerializer() : null);
        QuantizeOnServer = quantizeOnServer;
    }

    /// <inheritdoc />
    public TickPhase Phase => TickPhase.FixedPhysics;

    /// <inheritdoc />
    public SystemAccessDescriptor Access { get; } = new SystemAccessDescriptor()
        .Read<RigidBody3DData>()
        .Write<NetBodyState>();

    /// <summary>
    /// Gets or sets whether captured states are quantized and snapped back into server bodies.
    /// </summary>
    public bool QuantizeOnServer { get; set; }

    /// <summary>
    /// Gets or sets the current server simulation tick stamped into captured <see cref="NetBodyState.SnapshotTick"/> values.
    /// Incremented automatically on each <see cref="Execute"/> call.
    /// </summary>
    public NetTick CurrentTick { get; set; }

    /// <summary>
    /// Gets the number of bodies captured during the most recent execution.
    /// </summary>
    public int LastCapturedBodyCount { get; private set; }

    /// <inheritdoc />
    public void Execute(EntityWorld world, float deltaTime)
    {
        ArgumentNullException.ThrowIfNull(world);

        CurrentTick = CurrentTick.Add(1u);

        ComponentTable<NetBodyState> netTable = world.Table<NetBodyState>();
        if (netTable.Count == 0)
        {
            LastCapturedBodyCount = 0;
            return;
        }

        ComponentTable<RigidBody3DData> rbTable = world.Table<RigidBody3DData>();
        ReadOnlySpan<EntityId> netEntities = netTable.Entities;
        int count = 0;

        for (int i = 0; i < netEntities.Length; i++)
        {
            EntityId id = netEntities[i];
            if (!rbTable.Has(id))
            {
                continue;
            }

            ref readonly RigidBody3DData rb = ref rbTable.GetReadOnlyRef(id);
            if (!rb.Body.IsValid)
            {
                continue;
            }

            EnsureCapacity(count + 1);
            _handles[count] = rb.Body;
            _entities[count] = id;
            count++;
        }

        if (count == 0)
        {
            LastCapturedBodyCount = 0;
            return;
        }

        Span<PhysicsBodyHandle> handleSpan = _handles.AsSpan(0, count);
        Span<BodyState> stateSpan = _states.AsSpan(0, count);
        _physics.ReadBodyStates(handleSpan, stateSpan);

        bool snapBack = QuantizeOnServer && _serializer is not null;
        for (int i = 0; i < count; i++)
        {
            ref BodyState st = ref stateSpan[i];
            ref NetBodyState existing = ref netTable.GetRef(_entities[i]);
            var netState = new NetBodyState(st.Position, st.Rotation, st.LinearVelocity, st.AngularVelocity, !st.Awake, CurrentTick);
            if (snapBack)
            {
                _serializer!.Quantize(in netState, out netState);
                st = new BodyState(netState.Position, netState.Rotation, netState.LinearVelocity, netState.AngularVelocity, !netState.AtRest);
            }

            // Preserve previous SnapshotTick for unchanged sleeping bodies so delta compression remains zero-byte.
            if (netState.AtRest &&
                existing.AtRest &&
                netState.Position.Equals(existing.Position) &&
                netState.Rotation.Equals(existing.Rotation) &&
                netState.LinearVelocity.Equals(existing.LinearVelocity) &&
                netState.AngularVelocity.Equals(existing.AngularVelocity))
            {
                netState.SnapshotTick = existing.SnapshotTick;
            }

            existing = netState;
        }

        if (snapBack)
        {
            _physics.WriteBodyStates(handleSpan, stateSpan);
        }

        LastCapturedBodyCount = count;
    }

    private void EnsureCapacity(int required)
    {
        if (required <= _handles.Length)
        {
            return;
        }

        int newCap = System.Math.Max(required, _handles.Length * 2);
        Array.Resize(ref _handles, newCap);
        Array.Resize(ref _states, newCap);
        Array.Resize(ref _entities, newCap);
    }
}
