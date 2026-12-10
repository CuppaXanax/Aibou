using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Core.Math;

namespace Aibou.World;

/// <summary>
/// Provides statically provisioned Structure-of-Arrays (SoA) storage for entity transforms and parent-child hierarchies.
/// Separates hot simulation columns (positions, rotations, scales) from derived world matrices so non-rendered or static entities avoid unnecessary memory traffic.
/// </summary>
public sealed class TransformStorage
{
    private const byte FlagActive = 1 << 0;
    private const byte FlagDirty = 1 << 1;

    private readonly Vector3[] _positions;
    private readonly Quaternion[] _rotations;
    private readonly Vector3[] _scales;
    private readonly int[] _parentSlots;
    private readonly byte[] _flags;
    private readonly byte[] _generations;
    private readonly int[] _freeList;

    // Derived transform columns materialized selectively on demand
    private Matrix4x4[]? _worldMatrices;
    private Matrix4x4[]? _previousWorldMatrices;

    private int _freeCount;
    private int _highWaterSlot;

    public int Capacity => _positions.Length;
    public int ActiveCount => _positions.Length - _freeCount;
    public int HighWaterSlot => _highWaterSlot;

    public Span<Vector3> Positions => _positions.AsSpan(0, _highWaterSlot);
    public Span<Quaternion> Rotations => _rotations.AsSpan(0, _highWaterSlot);
    public Span<Vector3> Scales => _scales.AsSpan(0, _highWaterSlot);

    public TransformStorage(int capacity = 4096)
    {
        _positions = new Vector3[capacity];
        _rotations = new Quaternion[capacity];
        _scales = new Vector3[capacity];
        _parentSlots = new int[capacity];
        _flags = new byte[capacity];
        _generations = new byte[capacity];
        _freeList = new int[capacity];

        for (int i = 0; i < capacity; i++)
        {
            _generations[i] = 1;
            _freeList[i] = capacity - 1 - i;
            _parentSlots[i] = -1;
            _rotations[i] = Quaternion.Identity;
            _scales[i] = Vector3.One;
        }
        _freeCount = capacity;
        _highWaterSlot = 0;
    }

    public EntityId Allocate(in Transform initialLocal)
    {
        if (_freeCount == 0)
            throw new InvalidOperationException($"TransformStorage capacity ({_positions.Length}) exhausted.");

        int slot = _freeList[--_freeCount];
        byte gen = _generations[slot];
        _positions[slot] = initialLocal.Position;
        _rotations[slot] = initialLocal.Rotation;
        _scales[slot] = initialLocal.Scale;
        _parentSlots[slot] = -1;
        _flags[slot] = FlagActive | FlagDirty;

        if (slot + 1 > _highWaterSlot) _highWaterSlot = slot + 1;
        return new EntityId(slot, gen);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsValid(EntityId id) =>
        id.IsValid && id.SlotIndex < _positions.Length && _generations[id.SlotIndex] == id.Generation && (_flags[id.SlotIndex] & FlagActive) != 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsRoot(EntityId id) => IsValid(id) && _parentSlots[id.SlotIndex] < 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref Vector3 GetPositionRef(int slotIndex) => ref _positions[slotIndex];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref Quaternion GetRotationRef(int slotIndex) => ref _rotations[slotIndex];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref Vector3 GetScaleRef(int slotIndex) => ref _scales[slotIndex];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void MarkDirty(int slotIndex) => _flags[slotIndex] |= FlagDirty;

    public void SetParent(EntityId child, EntityId parent)
    {
        if (!IsValid(child)) return;
        int parentSlot = parent.IsValid && IsValid(parent) && parent.SlotIndex != child.SlotIndex
            ? parent.SlotIndex
            : -1;
        _parentSlots[child.SlotIndex] = parentSlot;
        _flags[child.SlotIndex] |= FlagDirty;
    }

    public void Free(EntityId id)
    {
        if (!IsValid(id)) return;
        int slot = id.SlotIndex;
        for (int i = 0; i < _highWaterSlot; i++)
        {
            if ((_flags[i] & FlagActive) != 0 && _parentSlots[i] == slot)
            {
                _parentSlots[i] = -1;
                _flags[i] |= FlagDirty;
            }
        }
        _flags[slot] = 0;
        _parentSlots[slot] = -1;
        byte nextGen = (byte)(_generations[slot] + 1);
        if (nextGen == 0) nextGen = 1;
        _generations[slot] = nextGen;
        _freeList[_freeCount++] = slot;
    }

    /// <summary>
    /// Releases all active entity transforms in O(capacity) time while incrementing generations for every previously active slot so stale handles remain invalid.
    /// </summary>
    public void FreeAll()
    {
        int cap = _positions.Length;
        for (int i = 0; i < _highWaterSlot; i++)
        {
            if ((_flags[i] & FlagActive) != 0)
            {
                byte nextGen = (byte)(_generations[i] + 1);
                if (nextGen == 0) nextGen = 1;
                _generations[i] = nextGen;
            }
            _flags[i] = 0;
            _parentSlots[i] = -1;
        }

        for (int i = 0; i < cap; i++)
        {
            _freeList[i] = cap - 1 - i;
        }
        _freeCount = cap;
        _highWaterSlot = 0;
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
        return ComputeWorldMatrix(slotIndex, depth: 0);
    }

    /// <summary>
    /// Recomputes derived world matrices for dirty or parented entities across [startInclusive, endExclusive).
    /// Performs zero managed allocations and is safe to execute across parallel worker slices when roots/children are ordered or read-only on parents.
    /// </summary>
    public void PropagateWorldMatricesRange(int startInclusive, int endExclusive)
    {
        var worldMats = _worldMatrices;
        if (worldMats is null) return;

        var prevMats = _previousWorldMatrices;
        int limit = System.Math.Min(endExclusive, _highWaterSlot);

        for (int i = startInclusive; i < limit; i++)
        {
            byte f = _flags[i];
            if ((f & FlagActive) == 0) continue;

            if (prevMats is not null)
            {
                prevMats[i] = worldMats[i];
            }

            if (_parentSlots[i] < 0)
            {
                if ((f & FlagDirty) != 0)
                {
                    worldMats[i] = ComposeLocalMatrix(i);
                    _flags[i] = (byte)(f & ~FlagDirty);
                }
            }
            else
            {
                worldMats[i] = ComputeWorldMatrix(i, depth: 0);
                _flags[i] = (byte)(f & ~FlagDirty);
            }
        }
    }

    /// <summary>
    /// Recomputes derived world matrices for dirty or parented entities when matrix storage has been materialized.
    /// Performs zero managed allocations.
    /// </summary>
    public void PropagateWorldMatrices() => PropagateWorldMatricesRange(0, _highWaterSlot);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Matrix4x4 ComposeLocalMatrix(int slot) =>
        Matrix4x4.CreateScale(_scales[slot]) *
        Matrix4x4.CreateFromQuaternion(_rotations[slot]) *
        Matrix4x4.CreateTranslation(_positions[slot]);

    private Matrix4x4 ComputeWorldMatrix(int slot, int depth)
    {
        Matrix4x4 local = ComposeLocalMatrix(slot);
        int parent = _parentSlots[slot];
        if (parent < 0 || depth > 32) return local;
        return local * ComputeWorldMatrix(parent, depth + 1);
    }
}
