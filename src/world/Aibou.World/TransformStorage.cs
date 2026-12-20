using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Core.Math;

namespace Aibou.World;

/// <summary>
/// Provides statically provisioned Structure-of-Arrays (SoA) storage for entity transforms and parent-child hierarchies.
/// Separates hot simulation columns (positions, rotations, scales) from derived world matrices so non-rendered or static entities avoid unnecessary memory traffic.
/// </summary>
public sealed class TransformStorage : ISpatialStorage
{
    private const byte FlagDirty = 1 << 1;

    private readonly EntityRegistry _registry;
    private readonly bool _ownsRegistry;
    private readonly Vector3[] _positions;
    private readonly Quaternion[] _rotations;
    private readonly Vector3[] _scales;
    private readonly int[] _parentSlots;
    internal TransformHierarchy Hierarchy { get; }
    private readonly byte[] _flags;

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
    public Span<Vector3> Positions => _positions.AsSpan(0, _registry.HighWaterSlot);
    /// <summary>Gets the rotations.</summary>
    public Span<Quaternion> Rotations => _rotations.AsSpan(0, _registry.HighWaterSlot);
    /// <summary>Gets the scales.</summary>
    public Span<Vector3> Scales => _scales.AsSpan(0, _registry.HighWaterSlot);

    /// <summary>Initializes a new instance of <see cref="TransformStorage"/>.</summary>
    public TransformStorage(int capacity = 4096)
        : this(new EntityRegistry(capacity), ownsRegistry: true)
    {
    }

    internal TransformStorage(EntityRegistry registry)
        : this(registry, ownsRegistry: false)
    {
    }

    private TransformStorage(EntityRegistry registry, bool ownsRegistry)
    {
        _registry = registry;
        _ownsRegistry = ownsRegistry;
        int capacity = registry.Capacity;

        _positions = new Vector3[capacity];
        _rotations = new Quaternion[capacity];
        _scales = new Vector3[capacity];
        Hierarchy = new TransformHierarchy(capacity);
        _parentSlots = Hierarchy.Parents;
        _flags = new byte[capacity];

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
        _flags[slot] = FlagDirty;
        return id;
    }

    /// <summary>Initializes per-entity storage when the registry allocates a slot.</summary>
    public void OnAllocated(int slot)
    {
        _positions[slot] = Vector3.Zero;
        _rotations[slot] = Quaternion.Identity;
        _scales[slot] = Vector3.One;
        _flags[slot] = FlagDirty;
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
    public ref Vector3 GetPositionRef(int slotIndex) => ref _positions[slotIndex];

    /// <summary>Gets the rotation ref.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref Quaternion GetRotationRef(int slotIndex) => ref _rotations[slotIndex];

    /// <summary>Gets the scale ref.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref Vector3 GetScaleRef(int slotIndex) => ref _scales[slotIndex];

    /// <summary>Sets the transform.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetTransform(int slotIndex, in Transform value)
    {
        _positions[slotIndex] = value.Position;
        _rotations[slotIndex] = value.Rotation;
        _scales[slotIndex] = value.Scale;
        _flags[slotIndex] |= FlagDirty;
    }

    /// <summary>Marks the transform and its descendants for world-transform recomputation.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void MarkDirty(int slotIndex) => _flags[slotIndex] |= FlagDirty;

    /// <summary>Sets a live parent, or detaches with <see cref="EntityId.Invalid"/>. Cycles are rejected.</summary>
    public void SetParent(EntityId child, EntityId parent)
    {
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

            byte f = _flags[i];

            if (prevMats is not null)
            {
                prevMats[i] = worldMats[i];
            }

            if (_parentSlots[i] < 0)
            {
                int child = wholeForest ? Hierarchy.FirstChild(i) : -1;
                if ((f & FlagDirty) != 0 || child >= 0)
                {
                    worldMats[i] = ComposeLocalMatrix(i);
                    _flags[i] = (byte)(f & ~FlagDirty);
                }
                for (; child >= 0; child = Hierarchy.NextDescendant(child))
                {
                    if (prevMats is not null)
                    {
                        prevMats[child] = worldMats[child];
                    }
                    worldMats[child] = ComposeLocalMatrix(child) * worldMats[_parentSlots[child]];
                    _flags[child] = (byte)(_flags[child] & ~FlagDirty);
                }
            }
            else
            {
                worldMats[i] = ComputeWorldMatrix(i);
                _flags[i] = (byte)(f & ~FlagDirty);
            }
        }
    }

    /// <summary>
    /// Recomputes derived world matrices for dirty or parented entities when matrix storage has been materialized.
    /// Performs zero managed allocations.
    /// </summary>
    public void PropagateWorldMatrices() => PropagateWorldMatricesRange(0, _registry.HighWaterSlot);

    /// <summary>Propagates local transforms through the hierarchy to compute world transforms.</summary>
    public void Propagate() => PropagateWorldMatrices();

    /// <summary>
    /// Shifts all active root entity positions by <paramref name="localShiftDelta"/> and updates cached world matrices so parent-child relative transforms remain exact with zero allocations.
    /// </summary>
    public void ShiftOrigin(Vector3 localShiftDelta)
    {
        if (localShiftDelta == Vector3.Zero)
        {
            return;
        }

        int highWater = _registry.HighWaterSlot;
        var worldMats = _worldMatrices;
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
                    _flags[i] |= FlagDirty;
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

                if ((_flags[i] & FlagDirty) == 0)
                {
                    worldMats[i].Translation += localShiftDelta;
                }
                else
                {
                    worldMats[i] = ComputeWorldMatrix(i);
                    _flags[i] = (byte)(_flags[i] & ~FlagDirty);
                }

                if (prevMats is not null)
                {
                    prevMats[i].Translation += localShiftDelta;
                }
            }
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
