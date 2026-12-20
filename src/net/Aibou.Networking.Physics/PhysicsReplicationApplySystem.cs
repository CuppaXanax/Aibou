using System.Numerics;
using Aibou.Physics;
using Aibou.World;
using Aibou.World.Components;

namespace Aibou.Networking.Physics;

/// <summary>
/// Client-side <see cref="TickPhase.FixedPhysics"/> system that applies replicated <see cref="NetBodyState"/> snapshots to <see cref="IPhysicsWorld3D"/> via batched <see cref="IPhysicsWorld3D.WriteBodyStates"/>, records visual pose errors in <see cref="RenderPoseOffset"/> without contaminating simulation <see cref="TransformStorage"/>, and smoothly decays <see cref="RenderPoseOffset"/> exponentially each step.
/// </summary>
public sealed class PhysicsReplicationApplySystem : IWorldSystem
{
    private readonly IPhysicsWorld3D _physics;

    private PhysicsBodyHandle[] _handles = new PhysicsBodyHandle[64];
    private BodyState[] _currentStates = new BodyState[64];
    private BodyState[] _targetStates = new BodyState[64];
    private EntityId[] _entities = new EntityId[64];

    private bool[] _appliedValid = new bool[64];
    private uint[] _appliedGenerations = new uint[64];
    private NetBodyState[] _appliedStates = new NetBodyState[64];

    /// <summary>
    /// Initializes a new instance of the <see cref="PhysicsReplicationApplySystem"/> class.
    /// </summary>
    /// <param name="physics">The client 3D physics world.</param>
    /// <param name="positionTauSeconds">Nominal exponential decay time constant for position error in seconds. Defaults to 0.10 s.</param>
    /// <param name="rotationTauSeconds">Nominal exponential decay time constant for rotation error in seconds. Defaults to 0.08 s.</param>
    /// <param name="teleportPositionThreshold">Position error distance in meters above which visual offset snaps to zero. Defaults to 2.0 m.</param>
    /// <param name="teleportRotationThresholdRadians">Rotation error angle in radians above which visual offset snaps to identity. Defaults to pi/2 (90 degrees).</param>
    public PhysicsReplicationApplySystem(
        IPhysicsWorld3D physics,
        float positionTauSeconds = 0.10f,
        float rotationTauSeconds = 0.08f,
        float teleportPositionThreshold = 2.0f,
        float teleportRotationThresholdRadians = MathF.PI * 0.5f)
    {
        ArgumentNullException.ThrowIfNull(physics);
        _physics = physics;
        PositionTauSeconds = positionTauSeconds;
        RotationTauSeconds = rotationTauSeconds;
        TeleportPositionThreshold = teleportPositionThreshold;
        TeleportRotationThresholdRadians = teleportRotationThresholdRadians;
    }

    /// <inheritdoc />
    public TickPhase Phase => TickPhase.FixedPhysics;

    /// <inheritdoc />
    public SystemAccessDescriptor Access { get; } = new SystemAccessDescriptor()
        .Read<RigidBody3DData>()
        .Read<NetBodyState>()
        .Write<Transform3DAccess>()
        .Write<RenderPoseOffset>();

    /// <summary>Gets or sets the nominal exponential decay time constant for position error in seconds.</summary>
    public float PositionTauSeconds { get; set; }

    /// <summary>Gets or sets the nominal exponential decay time constant for rotation error in seconds.</summary>
    public float RotationTauSeconds { get; set; }

    /// <summary>Gets or sets the position error threshold in meters above which the visual offset snaps immediately.</summary>
    public float TeleportPositionThreshold { get; set; }

    /// <summary>Gets or sets the rotation error threshold in radians above which the visual offset snaps immediately.</summary>
    public float TeleportRotationThresholdRadians { get; set; }

    /// <summary>Gets or sets the current client simulation tick used to compute snapshot age for velocity extrapolation. Leave at <c>default</c> to disable tick-age extrapolation.</summary>
    public NetTick CurrentTick { get; set; }

    /// <summary>Gets or sets the maximum number of ticks by which an awake snapshot may be extrapolated forward. Defaults to 15.</summary>
    public int MaxExtrapolationTicks { get; set; } = 15;

    /// <summary>Gets the number of replicated physics bodies applied during the most recent execution.</summary>
    public int LastAppliedBodyCount { get; private set; }

    /// <inheritdoc />
    public void Execute(EntityWorld world, float deltaTime)
    {
        ArgumentNullException.ThrowIfNull(world);

        ComponentTable<NetBodyState> netTable = world.Table<NetBodyState>();
        ComponentTable<RigidBody3DData> rbTable = world.Table<RigidBody3DData>();
        ComponentTable<RenderPoseOffset> offsetTable = world.Table<RenderPoseOffset>();
        TransformStorage transforms = world.Transforms;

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

            ref readonly NetBodyState net = ref netTable.GetReadOnlyRef(id);
            if (!IsNewSnapshot(id, in net))
            {
                continue;
            }

            EnsureCapacity(count + 1);
            _handles[count] = rb.Body;
            _entities[count] = id;
            count++;
        }

        if (count > 0)
        {
            Span<PhysicsBodyHandle> handleSpan = _handles.AsSpan(0, count);
            Span<BodyState> currentSpan = _currentStates.AsSpan(0, count);
            Span<BodyState> targetSpan = _targetStates.AsSpan(0, count);

            _physics.ReadBodyStates(handleSpan, currentSpan);

            int writeCount = 0;
            for (int i = 0; i < count; i++)
            {
                EntityId id = _entities[i];
                ref readonly NetBodyState net = ref netTable.GetReadOnlyRef(id);
                ref readonly BodyState cur = ref currentSpan[i];

                Vector3 targetPos = net.Position;
                if (!net.AtRest && CurrentTick.Value != 0u && net.SnapshotTick.Value != 0u && deltaTime > 0f && float.IsFinite(deltaTime))
                {
                    int ageTicks = CurrentTick.Difference(net.SnapshotTick);
                    if (ageTicks > 0)
                    {
                        int clampedAge = System.Math.Min(ageTicks, System.Math.Max(0, MaxExtrapolationTicks));
                        targetPos += net.LinearVelocity * (clampedAge * deltaTime);
                    }
                }

                Quaternion targetRot = net.Rotation.LengthSquared() > 1e-6f
                    ? Quaternion.Normalize(net.Rotation)
                    : Quaternion.Identity;
                Quaternion curRot = cur.Rotation.LengthSquared() > 1e-6f
                    ? Quaternion.Normalize(cur.Rotation)
                    : Quaternion.Identity;

                Vector3 existingPosOff = Vector3.Zero;
                Quaternion existingRotOff = Quaternion.Identity;
                if (offsetTable.Has(id))
                {
                    ref readonly RenderPoseOffset existing = ref offsetTable.GetReadOnlyRef(id);
                    existingPosOff = existing.PositionOffset;
                    existingRotOff = existing.RotationOffset.LengthSquared() > 1e-6f
                        ? Quaternion.Normalize(existing.RotationOffset)
                        : Quaternion.Identity;
                }

                // Compute current visual pose before applying authoritative physics state.
                Vector3 oldVisualPos = cur.Position + existingPosOff;
                Quaternion oldVisualRot = Quaternion.Normalize(existingRotOff * curRot);

                Vector3 posError = oldVisualPos - targetPos;
                Quaternion rotError = Quaternion.Normalize(oldVisualRot * Quaternion.Inverse(targetRot));
                float rotAngle = 2f * MathF.Acos(System.Math.Clamp(MathF.Abs(rotError.W), 0f, 1f));

                if (posError.Length() > TeleportPositionThreshold || rotAngle > TeleportRotationThresholdRadians)
                {
                    offsetTable.Set(id, RenderPoseOffset.Identity);
                }
                else if (posError.LengthSquared() > 1e-8f || rotAngle > 1e-4f)
                {
                    offsetTable.Set(id, new RenderPoseOffset(posError, rotError));
                }

                _handles[writeCount] = _handles[i];
                targetSpan[writeCount] = new BodyState(
                    targetPos,
                    targetRot,
                    net.LinearVelocity,
                    net.AngularVelocity,
                    !net.AtRest);
                writeCount++;

                // Keep simulation TransformStorage equal to authoritative physics pose (never adding RenderPoseOffset!).
                int slot = id.SlotIndex;
                transforms.GetPositionRef(slot) = targetPos;
                transforms.GetRotationRef(slot) = targetRot;
                transforms.MarkDirty(slot);

                RecordAppliedSnapshot(id, in net);
            }

            if (writeCount > 0)
            {
                _physics.WriteBodyStates(_handles.AsSpan(0, writeCount), targetSpan.Slice(0, writeCount));
            }

            LastAppliedBodyCount = writeCount;
        }
        else
        {
            LastAppliedBodyCount = 0;
        }

        DecayRenderPoseOffsets(world, deltaTime, PositionTauSeconds, RotationTauSeconds);
    }

    /// <summary>
    /// Exponentially decays all <see cref="RenderPoseOffset"/> components in <paramref name="world"/> toward <see cref="RenderPoseOffset.Identity"/> without mutating <see cref="TransformStorage"/>.
    /// </summary>
    public static void DecayRenderPoseOffsets(
        EntityWorld world,
        float deltaTime,
        float positionTauSeconds = 0.10f,
        float rotationTauSeconds = 0.08f)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (deltaTime <= 0f || !float.IsFinite(deltaTime))
        {
            return;
        }

        ComponentTable<RenderPoseOffset> offsetTable = world.Table<RenderPoseOffset>();
        Span<RenderPoseOffset> offsets = offsetTable.Values;

        for (int i = 0; i < offsets.Length; i++)
        {
            ref RenderPoseOffset off = ref offsets[i];

            float posLen = off.PositionOffset.Length();
            if (posLen > 1e-5f)
            {
                float tau = positionTauSeconds;
                if (posLen < 0.05f)
                {
                    tau = System.Math.Min(tau, 0.05f);
                }
                else if (posLen > 0.50f)
                {
                    tau = System.Math.Max(tau, 0.20f);
                }

                float factor = tau > 1e-5f ? MathF.Exp(-deltaTime / tau) : 0f;
                off.PositionOffset *= factor;
                if (off.PositionOffset.LengthSquared() < 1e-8f)
                {
                    off.PositionOffset = Vector3.Zero;
                }
            }
            else
            {
                off.PositionOffset = Vector3.Zero;
            }

            if (off.RotationOffset.LengthSquared() > 1e-6f && off.RotationOffset != Quaternion.Identity)
            {
                float t = rotationTauSeconds > 1e-5f ? 1f - MathF.Exp(-deltaTime / rotationTauSeconds) : 1f;
                off.RotationOffset = Quaternion.Slerp(Quaternion.Normalize(off.RotationOffset), Quaternion.Identity, t);
                if (MathF.Abs(off.RotationOffset.W) > 0.999999f)
                {
                    off.RotationOffset = Quaternion.Identity;
                }
            }
            else
            {
                off.RotationOffset = Quaternion.Identity;
            }
        }
    }

    private bool IsNewSnapshot(EntityId id, in NetBodyState net)
    {
        int slot = id.SlotIndex;
        if (slot < 0 || slot >= _appliedValid.Length || !_appliedValid[slot] || _appliedGenerations[slot] != id.Generation)
        {
            return true;
        }

        ref readonly NetBodyState last = ref _appliedStates[slot];
        if (net.SnapshotTick.Value != 0u && last.SnapshotTick.Value != 0u)
        {
            int tickDiff = net.SnapshotTick.Difference(last.SnapshotTick);
            if (tickDiff > 0)
            {
                return true;
            }

            if (tickDiff < 0)
            {
                return false;
            }
        }

        return !net.Equals(last);
    }

    private void RecordAppliedSnapshot(EntityId id, in NetBodyState net)
    {
        int slot = id.SlotIndex;
        EnsureSlotCapacity(slot + 1);
        _appliedValid[slot] = true;
        _appliedGenerations[slot] = id.Generation;
        _appliedStates[slot] = net;
    }

    private void EnsureSlotCapacity(int required)
    {
        if (required <= _appliedValid.Length)
        {
            return;
        }

        int newCap = System.Math.Max(required, _appliedValid.Length * 2);
        Array.Resize(ref _appliedValid, newCap);
        Array.Resize(ref _appliedGenerations, newCap);
        Array.Resize(ref _appliedStates, newCap);
    }

    private void EnsureCapacity(int required)
    {
        if (required <= _handles.Length)
        {
            return;
        }

        int newCap = System.Math.Max(required, _handles.Length * 2);
        Array.Resize(ref _handles, newCap);
        Array.Resize(ref _currentStates, newCap);
        Array.Resize(ref _targetStates, newCap);
        Array.Resize(ref _entities, newCap);
    }
}
