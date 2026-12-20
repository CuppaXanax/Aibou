using System.Numerics;
using System.Runtime.CompilerServices;
using System.Threading;
using Aibou.Core.Jobs;
using Aibou.Core.Math;

namespace Aibou.World;

/// <summary>
/// Provides statically provisioned Structure-of-Arrays (SoA) storage for entity transforms and parent-child hierarchies.
/// Separates hot simulation columns (positions, rotations, scales) from derived world matrices so non-rendered or static entities avoid unnecessary memory traffic.
/// </summary>
public sealed class TransformStorage : ISpatialStorage
{
    private const byte FlagDirty = 1 << 1;
    private const byte FlagDescendantsDirty = 1 << 2;
    private const int FlagAlreadyPropagated = 1 << 3;
    private const int ParallelPropagationThreshold = 32;
    private const int ParallelPropagationBatchSize = 16;

    private readonly EntityRegistry _registry;
    private readonly EntityWorld? _world;
    private readonly bool _ownsRegistry;
    private readonly Vector3[] _positions;
    private readonly Quaternion[] _rotations;
    private readonly Vector3[] _scales;
    private readonly int[] _parentSlots;
    internal TransformHierarchy Hierarchy { get; }
    private readonly int[] _flags;
    private readonly int[] _propagationSlots;
    private readonly byte[] _propagationChanged;
    private readonly JobRangeDelegate _propagationRunner;
    private JobScheduler? _jobScheduler;
    private int _propagationLevelStart;
    private bool _rawTransformSpanAccessed;

    // Derived transform columns materialized selectively on demand
    private Matrix4x4[]? _worldMatrices;
    private Matrix4x4[]? _previousWorldMatrices;

    /// <summary>Gets the capacity.</summary>
    public int Capacity => _positions.Length;
    /// <summary>Gets the active count.</summary>
    public int ActiveCount => _registry.ActiveCount;
    /// <summary>Gets the high water slot.</summary>
    public int HighWaterSlot => _registry.HighWaterSlot;
    /// <summary>Gets the access token.</summary>
    public Type AccessToken => typeof(Transform3DAccess);

    /// <summary>Gets the positions.</summary>
    public Span<Vector3> Positions
    {
        get
        {
            WorldAccessGuard.CheckWrite(_world, AccessToken);
            _rawTransformSpanAccessed = true;
            return _positions.AsSpan(0, _registry.HighWaterSlot);
        }
    }
    /// <summary>Gets the positions as a read-only span.</summary>
    public ReadOnlySpan<Vector3> ReadOnlyPositions
    {
        get
        {
            WorldAccessGuard.CheckRead(_world, AccessToken);
            return _positions.AsSpan(0, _registry.HighWaterSlot);
        }
    }
    /// <summary>Gets the rotations.</summary>
    public Span<Quaternion> Rotations
    {
        get
        {
            WorldAccessGuard.CheckWrite(_world, AccessToken);
            _rawTransformSpanAccessed = true;
            return _rotations.AsSpan(0, _registry.HighWaterSlot);
        }
    }
    /// <summary>Gets the rotations as a read-only span.</summary>
    public ReadOnlySpan<Quaternion> ReadOnlyRotations
    {
        get
        {
            WorldAccessGuard.CheckRead(_world, AccessToken);
            return _rotations.AsSpan(0, _registry.HighWaterSlot);
        }
    }
    /// <summary>Gets the scales.</summary>
    public Span<Vector3> Scales
    {
        get
        {
            WorldAccessGuard.CheckWrite(_world, AccessToken);
            _rawTransformSpanAccessed = true;
            return _scales.AsSpan(0, _registry.HighWaterSlot);
        }
    }
    /// <summary>Gets the scales as a read-only span.</summary>
    public ReadOnlySpan<Vector3> ReadOnlyScales
    {
        get
        {
            WorldAccessGuard.CheckRead(_world, AccessToken);
            return _scales.AsSpan(0, _registry.HighWaterSlot);
        }
    }
    /// <summary>Gets the cached world matrices as a read-only span, or an empty span before matrix storage is allocated.</summary>
    public ReadOnlySpan<Matrix4x4> ReadOnlyWorldMatrices
    {
        get
        {
            WorldAccessGuard.CheckRead(_world, AccessToken);
            return _worldMatrices is null
                ? ReadOnlySpan<Matrix4x4>.Empty
                : _worldMatrices.AsSpan(0, _registry.HighWaterSlot);
        }
    }

    /// <summary>Initializes a new instance of <see cref="TransformStorage"/>.</summary>
    public TransformStorage(int capacity = 4096)
        : this(new EntityRegistry(capacity), ownsRegistry: true, world: null)
    {
    }

    internal TransformStorage(EntityRegistry registry, EntityWorld world)
        : this(registry, ownsRegistry: false, world: world)
    {
    }

    private TransformStorage(EntityRegistry registry, bool ownsRegistry, EntityWorld? world)
    {
        _registry = registry;
        _ownsRegistry = ownsRegistry;
        _world = world;
        int capacity = registry.Capacity;

        _positions = new Vector3[capacity];
        _rotations = new Quaternion[capacity];
        _scales = new Vector3[capacity];
        Hierarchy = new TransformHierarchy(capacity);
        _parentSlots = Hierarchy.Parents;
        _flags = new int[capacity];
        _propagationSlots = new int[capacity];
        _propagationChanged = new byte[capacity];
        _propagationRunner = PropagateRange;

        for (int i = 0; i < capacity; i++)
        {
            _rotations[i] = Quaternion.Identity;
            _scales[i] = Vector3.One;
        }
    }

    /// <summary>Allocates an entity slot and initializes its local transform from <paramref name="initialLocal"/>.</summary>
    public EntityId Allocate(in Transform initialLocal)
    {
        EntityId id = _registry.Allocate();
        int slot = id.SlotIndex;
        _positions[slot] = initialLocal.Position;
        _rotations[slot] = initialLocal.Rotation;
        _scales[slot] = initialLocal.Scale;
        MarkDirty(slot);
        return id;
    }

    /// <summary>Initializes per-entity storage when the registry allocates a slot.</summary>
    public void OnAllocated(int slot)
    {
        _positions[slot] = Vector3.Zero;
        _rotations[slot] = Quaternion.Identity;
        _scales[slot] = Vector3.One;
        MarkDirty(slot);
    }

    /// <summary>Clears per-entity storage when the registry releases a slot.</summary>
    public void OnFreed(int slot)
    {
        Hierarchy.Reparent(slot, -1);
        int child;
        while ((child = Hierarchy.FirstChild(slot)) >= 0)
        {
            Hierarchy.Reparent(child, -1);
            MarkDirty(child);
        }
        _flags[slot] = 0;
    }

    /// <summary>Determines whether this instance is valid.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsValid(EntityId id) => _registry.IsValid(id);

    /// <summary>Determines whether this instance is root.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsRoot(EntityId id) => _registry.IsValid(id) && _parentSlots[id.SlotIndex] < 0;

    /// <summary>Gets the position ref.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref Vector3 GetPositionRef(int slotIndex)
    {
        WorldAccessGuard.CheckWrite(_world, AccessToken);
        MarkDirty(slotIndex);
        return ref _positions[slotIndex];
    }

    /// <summary>Gets the local position by value.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Vector3 GetPosition(int slotIndex)
    {
        WorldAccessGuard.CheckRead(_world, AccessToken);
        return _positions[slotIndex];
    }

    /// <summary>Gets the rotation ref.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref Quaternion GetRotationRef(int slotIndex)
    {
        WorldAccessGuard.CheckWrite(_world, AccessToken);
        MarkDirty(slotIndex);
        return ref _rotations[slotIndex];
    }

    /// <summary>Gets the local rotation by value.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Quaternion GetRotation(int slotIndex)
    {
        WorldAccessGuard.CheckRead(_world, AccessToken);
        return _rotations[slotIndex];
    }

    /// <summary>Gets the scale ref.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref Vector3 GetScaleRef(int slotIndex)
    {
        WorldAccessGuard.CheckWrite(_world, AccessToken);
        MarkDirty(slotIndex);
        return ref _scales[slotIndex];
    }

    /// <summary>Gets the local scale by value.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Vector3 GetScale(int slotIndex)
    {
        WorldAccessGuard.CheckRead(_world, AccessToken);
        return _scales[slotIndex];
    }

    /// <summary>Sets the transform.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetTransform(int slotIndex, in Transform value)
    {
        WorldAccessGuard.CheckWrite(_world, AccessToken);
        _positions[slotIndex] = value.Position;
        _rotations[slotIndex] = value.Rotation;
        _scales[slotIndex] = value.Scale;
        MarkDirty(slotIndex);
    }

    /// <summary>Marks the transform and its descendants for world-transform recomputation.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void MarkDirty(int slotIndex)
    {
        WorldAccessGuard.CheckWrite(_world, AccessToken);
        Interlocked.And(ref _flags[slotIndex], ~FlagAlreadyPropagated);
        Interlocked.Or(ref _flags[slotIndex], FlagDirty);
        for (int parent = _parentSlots[slotIndex]; parent >= 0; parent = _parentSlots[parent])
        {
            Interlocked.Or(ref _flags[parent], FlagDescendantsDirty);
        }
    }

        internal void SetJobScheduler(JobScheduler? scheduler) => _jobScheduler = scheduler;

    /// <summary>Sets a live parent, or detaches with <see cref="EntityId.Invalid"/>. Cycles are rejected.</summary>
    public void SetParent(EntityId child, EntityId parent)
    {
        WorldAccessGuard.CheckWrite(_world, AccessToken);
        int parentSlot = TransformHierarchy.ResolveParent(_registry, child, parent);
        Hierarchy.Validate(child.SlotIndex, parentSlot);
        Hierarchy.Reparent(child.SlotIndex, parentSlot);
        MarkDirty(child.SlotIndex);
    }

    /// <summary>Clears the entity's spatial data and detaches its children; frees the registry slot only when this storage owns the registry.</summary>
    public void Free(EntityId id)
    {
        if (!_registry.IsValid(id))
        {
            return;
        }

        OnFreed(id.SlotIndex);
        if (_ownsRegistry)
        {
            _registry.Free(id);
        }
    }

    /// <summary>
    /// Releases all active entity transforms in O(capacity) time while incrementing generations for every previously active slot so stale handles remain invalid.
    /// </summary>
    public void FreeAll()
    {
        int highWater = _registry.HighWaterSlot;
        Array.Clear(_flags, 0, highWater);
        Hierarchy.Clear(highWater);
        if (_ownsRegistry)
        {
            _registry.FreeAll();
        }
    }

    /// <summary>
    /// Ensures derived world matrix storage is allocated for entities that require materialized matrices.
    /// </summary>
    public void EnsureWorldMatricesAllocated(bool includePreviousMatrices = false)
    {
        _worldMatrices ??= new Matrix4x4[_positions.Length];
        if (includePreviousMatrices)
        {
            _previousWorldMatrices ??= new Matrix4x4[_positions.Length];
        }
    }

    /// <summary>
    /// Computes or returns the resolved world matrix for the specified entity slot.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Matrix4x4 GetWorldMatrix(int slotIndex)
    {
        WorldAccessGuard.CheckRead(_world, AccessToken);
        if (_worldMatrices is not null && (_flags[slotIndex] & FlagDirty) == 0 && _parentSlots[slotIndex] < 0)
        {
            return _worldMatrices[slotIndex];
        }
        return ComputeWorldMatrix(slotIndex);
    }

    /// <summary>
    /// Recomputes derived world matrices for dirty or parented entities across [startInclusive, endExclusive).
    /// Performs zero managed allocations and is safe to execute across parallel worker slices when roots/children are ordered or read-only on parents.
    /// </summary>
    public void PropagateWorldMatricesRange(int startInclusive, int endExclusive)
    {
        WorldAccessGuard.CheckWrite(_world, AccessToken);
        var worldMats = _worldMatrices;
        if (worldMats is null)
        {
            return;
        }

        var prevMats = _previousWorldMatrices;
        int limit = System.Math.Min(endExclusive, _registry.HighWaterSlot);
        bool wholeForest = startInclusive == 0 && limit == _registry.HighWaterSlot;

        for (int i = startInclusive; i < limit; i++)
        {
            if (!_registry.IsSlotActive(i) || (wholeForest && _parentSlots[i] >= 0))
            {
                continue;
            }

            int f = _flags[i];

            if (prevMats is not null && (f & FlagAlreadyPropagated) == 0)
            {
                prevMats[i] = worldMats[i];
            }

            if (_parentSlots[i] < 0)
            {
                int child = wholeForest ? Hierarchy.FirstChild(i) : -1;
                if ((f & FlagDirty) != 0 || child >= 0)
                {
                    worldMats[i] = ComposeLocalMatrix(i);
                    bool retainDirty = !wholeForest && (f & FlagDirty) != 0 && Hierarchy.FirstChild(i) >= 0;
                    _flags[i] = wholeForest
                        ? 0
                        : (f & ~FlagDirty) | (retainDirty ? FlagDirty | FlagAlreadyPropagated : 0);
                }
                for (; child >= 0; child = Hierarchy.NextDescendant(child))
                {
                    if (prevMats is not null && (_flags[child] & FlagAlreadyPropagated) == 0)
                    {
                        prevMats[child] = worldMats[child];
                    }
                    worldMats[child] = ComposeLocalMatrix(child) * worldMats[_parentSlots[child]];
                    _flags[child] = wholeForest ? 0 : _flags[child] & ~FlagDirty;
                }
            }
            else
            {
                worldMats[i] = ComputeWorldMatrix(i);
                bool retainDirty = (f & FlagDirty) != 0 && Hierarchy.FirstChild(i) >= 0;
                _flags[i] = (f & ~FlagDirty) | (retainDirty ? FlagDirty | FlagAlreadyPropagated : 0);
            }
        }
    }

    /// <summary>
    /// Recomputes derived world matrices for dirty or parented entities when matrix storage has been materialized.
    /// Performs zero managed allocations.
    /// </summary>
    public void PropagateWorldMatrices()
    {
        WorldAccessGuard.CheckWrite(_world, AccessToken);
        var worldMats = _worldMatrices;
        if (worldMats is null)
        {
            return;
        }

        int highWater = _registry.HighWaterSlot;
        if (_rawTransformSpanAccessed)
        {
            PropagateWorldMatricesRange(0, highWater);
            _rawTransformSpanAccessed = false;
            return;
        }

        int count = 0;
        for (int i = 0; i < highWater; i++)
        {
            if (_registry.IsSlotActive(i) && _parentSlots[i] < 0 && _flags[i] != 0)
            {
                _propagationSlots[count++] = i;
            }
        }

        int levelStart = 0;
        while (levelStart < count)
        {
            int levelEnd = count;
            int levelCount = levelEnd - levelStart;
            _propagationLevelStart = levelStart;
            JobScheduler? scheduler = _jobScheduler;
            if (scheduler is { WorkerCount: > 0 } && levelCount >= ParallelPropagationThreshold)
            {
                scheduler.DispatchParallelFor(
                    levelCount,
                    ParallelPropagationBatchSize,
                    _propagationRunner,
                    adaptiveInlineThreshold: ParallelPropagationThreshold);
            }
            else
            {
                PropagateRange(0, levelCount, 0);
            }

            for (int index = levelStart; index < levelEnd; index++)
            {
                int slot = _propagationSlots[index];
                bool changed = _propagationChanged[slot] != 0;
                for (int child = Hierarchy.FirstChild(slot); child >= 0; child = Hierarchy.NextSibling(child))
                {
                    if (changed || _flags[child] != 0)
                    {
                        _propagationSlots[count++] = child;
                    }
                }
            }
            levelStart = levelEnd;
        }
    }

    private void PropagateRange(int start, int end, int _)
    {
        var worldMats = _worldMatrices!;
        var previous = _previousWorldMatrices;
        int levelStart = _propagationLevelStart;
        for (int index = start; index < end; index++)
        {
            int slot = _propagationSlots[levelStart + index];
            int flags = _flags[slot];
            int parent = _parentSlots[slot];
            bool changed = (flags & FlagDirty) != 0
                || (parent >= 0 && _propagationChanged[parent] != 0);

            if (changed)
            {
                if (previous is not null && (flags & FlagAlreadyPropagated) == 0)
                {
                    previous[slot] = worldMats[slot];
                }
                worldMats[slot] = ComposeLocalMatrix(slot);
                if (parent >= 0)
                {
                    worldMats[slot] *= worldMats[parent];
                }
            }

            _propagationChanged[slot] = changed ? (byte)1 : (byte)0;
            _flags[slot] = 0;
        }
    }

    /// <summary>Propagates local transforms through the hierarchy to compute world transforms.</summary>
    public void Propagate() => PropagateWorldMatrices();

    /// <summary>
    /// Shifts all active root entity positions by <paramref name="localShiftDelta"/> and updates cached world matrices so parent-child relative transforms remain exact with zero allocations.
    /// </summary>
    public void ShiftOrigin(Vector3 localShiftDelta)
    {
        WorldAccessGuard.CheckWrite(_world, AccessToken);
        if (localShiftDelta == Vector3.Zero)
        {
            return;
        }

        int highWater = _registry.HighWaterSlot;
        var worldMats = _worldMatrices;
        if (worldMats is not null)
        {
            PropagateWorldMatrices();
        }
        var prevMats = _previousWorldMatrices;

        for (int i = 0; i < highWater; i++)
        {
            if (!_registry.IsSlotActive(i))
            {
                continue;
            }

            if (_parentSlots[i] < 0)
            {
                _positions[i] += localShiftDelta;
                if (worldMats is null)
                {
                    MarkDirty(i);
                }
            }
        }

        if (worldMats is not null)
        {
            for (int i = 0; i < highWater; i++)
            {
                if (!_registry.IsSlotActive(i))
                {
                    continue;
                }

                worldMats[i].Translation += localShiftDelta;

                if (prevMats is not null)
                {
                    prevMats[i].Translation += localShiftDelta;
                }
            }

            Array.Clear(_flags, 0, highWater);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Matrix4x4 ComposeLocalMatrix(int slot) =>
        Matrix4x4.CreateScale(_scales[slot]) *
        Matrix4x4.CreateFromQuaternion(_rotations[slot]) *
        Matrix4x4.CreateTranslation(_positions[slot]);

    private Matrix4x4 ComputeWorldMatrix(int slot)
    {
        Matrix4x4 result = ComposeLocalMatrix(slot);
        for (int parent = _parentSlots[slot]; parent >= 0; parent = _parentSlots[parent])
        {
            result *= ComposeLocalMatrix(parent);
        }
        return result;
    }
}
