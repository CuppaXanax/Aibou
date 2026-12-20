using System.Numerics;
using System.Runtime.CompilerServices;
using System.Threading;
using Aibou.Core.Jobs;
using Aibou.Core.Math;

namespace Aibou.World;

/// <summary>
/// Provides statically provisioned Structure-of-Arrays (SoA) storage for two-dimensional entity transforms, parent-child hierarchies, and derived <see cref="Matrix3x2"/> world matrices.
/// </summary>
public sealed class Transform2DStorage : ISpatialStorage
{
    private const int FlagDirty = 1 << 0;
    private const int FlagDescendantsDirty = 1 << 1;
    private const int ParallelPropagationThreshold = 32;
    private const int ParallelPropagationBatchSize = 16;

    private readonly EntityRegistry _registry;
    private readonly EntityWorld? _world;
    private readonly bool _ownsRegistry;
    private readonly Vector2[] _positions;
    private readonly float[] _rotations;
    private readonly Vector2[] _scales;
    private readonly float[] _depths;
    private readonly int[] _parentSlots;
    internal TransformHierarchy Hierarchy { get; }
    private readonly Matrix3x2[] _worldMatrices;
    private readonly int[] _flags;
    private readonly int[] _propagationSlots;
    private readonly byte[] _propagationChanged;
    private readonly JobRangeDelegate _propagationRunner;
    private JobScheduler? _jobScheduler;
    private int _propagationLevelStart;
    private bool _rawTransformSpanAccessed;

    /// <summary>Gets the capacity.</summary>
    public int Capacity => _positions.Length;
    /// <summary>Gets the active count.</summary>
    public int ActiveCount => _registry.ActiveCount;
    /// <summary>Gets the high water slot.</summary>
    public int HighWaterSlot => _registry.HighWaterSlot;
    /// <summary>Gets the access token.</summary>
    public Type AccessToken => typeof(Transform2DAccess);

    /// <summary>Gets the positions.</summary>
    public Span<Vector2> Positions
    {
        get
        {
            WorldAccessGuard.CheckWrite(_world, AccessToken);
            _rawTransformSpanAccessed = true;
            return _positions.AsSpan(0, _registry.HighWaterSlot);
        }
    }
    /// <summary>Gets the positions as a read-only span.</summary>
    public ReadOnlySpan<Vector2> ReadOnlyPositions
    {
        get
        {
            WorldAccessGuard.CheckRead(_world, AccessToken);
            return _positions.AsSpan(0, _registry.HighWaterSlot);
        }
    }
    /// <summary>Gets the rotations.</summary>
    public Span<float> Rotations
    {
        get
        {
            WorldAccessGuard.CheckWrite(_world, AccessToken);
            _rawTransformSpanAccessed = true;
            return _rotations.AsSpan(0, _registry.HighWaterSlot);
        }
    }
    /// <summary>Gets the rotations as a read-only span.</summary>
    public ReadOnlySpan<float> ReadOnlyRotations
    {
        get
        {
            WorldAccessGuard.CheckRead(_world, AccessToken);
            return _rotations.AsSpan(0, _registry.HighWaterSlot);
        }
    }
    /// <summary>Gets the scales.</summary>
    public Span<Vector2> Scales
    {
        get
        {
            WorldAccessGuard.CheckWrite(_world, AccessToken);
            _rawTransformSpanAccessed = true;
            return _scales.AsSpan(0, _registry.HighWaterSlot);
        }
    }
    /// <summary>Gets the scales as a read-only span.</summary>
    public ReadOnlySpan<Vector2> ReadOnlyScales
    {
        get
        {
            WorldAccessGuard.CheckRead(_world, AccessToken);
            return _scales.AsSpan(0, _registry.HighWaterSlot);
        }
    }
    /// <summary>Gets the depths.</summary>
    public Span<float> Depths
    {
        get
        {
            WorldAccessGuard.CheckWrite(_world, AccessToken);
            _rawTransformSpanAccessed = true;
            return _depths.AsSpan(0, _registry.HighWaterSlot);
        }
    }
    /// <summary>Gets the depths as a read-only span.</summary>
    public ReadOnlySpan<float> ReadOnlyDepths
    {
        get
        {
            WorldAccessGuard.CheckRead(_world, AccessToken);
            return _depths.AsSpan(0, _registry.HighWaterSlot);
        }
    }
    /// <summary>Gets the world matrices.</summary>
    public Span<Matrix3x2> WorldMatrices
    {
        get
        {
            WorldAccessGuard.CheckWrite(_world, AccessToken);
            return _worldMatrices.AsSpan(0, _registry.HighWaterSlot);
        }
    }

    /// <summary>Gets the world matrices as a read-only span.</summary>
    public ReadOnlySpan<Matrix3x2> ReadOnlyWorldMatrices
    {
        get
        {
            WorldAccessGuard.CheckRead(_world, AccessToken);
            return _worldMatrices.AsSpan(0, _registry.HighWaterSlot);
        }
    }

    /// <summary>Initializes a new instance of <see cref="Transform2DStorage"/>.</summary>
    public Transform2DStorage(int capacity = 4096)
        : this(new EntityRegistry(capacity), ownsRegistry: true, world: null)
    {
    }

    internal Transform2DStorage(EntityRegistry registry, EntityWorld world)
        : this(registry, ownsRegistry: false, world: world)
    {
    }

    private Transform2DStorage(EntityRegistry registry, bool ownsRegistry, EntityWorld? world)
    {
        _registry = registry;
        _ownsRegistry = ownsRegistry;
        _world = world;
        int capacity = registry.Capacity;

        _positions = new Vector2[capacity];
        _rotations = new float[capacity];
        _scales = new Vector2[capacity];
        _depths = new float[capacity];
        Hierarchy = new TransformHierarchy(capacity);
        _parentSlots = Hierarchy.Parents;
        _worldMatrices = new Matrix3x2[capacity];
        _flags = new int[capacity];
        _propagationSlots = new int[capacity];
        _propagationChanged = new byte[capacity];
        _propagationRunner = PropagateRange;

        for (int i = 0; i < capacity; i++)
        {
            _scales[i] = Vector2.One;
            _worldMatrices[i] = Matrix3x2.Identity;
        }
    }

    /// <summary>Allocates an entity slot and initializes its local transform from <paramref name="initialLocal"/>.</summary>
    public EntityId Allocate(in Transform2D initialLocal)
    {
        EntityId id = _registry.Allocate();
        int slot = id.SlotIndex;
        _positions[slot] = initialLocal.Position;
        _rotations[slot] = initialLocal.Rotation;
        _scales[slot] = initialLocal.Scale;
        _depths[slot] = initialLocal.Depth;
        _worldMatrices[slot] = ComposeLocalMatrix(slot);
        MarkDirty(slot);
        return id;
    }

    /// <summary>Initializes per-entity storage when the registry allocates a slot.</summary>
    public void OnAllocated(int slot)
    {
        _positions[slot] = Vector2.Zero;
        _rotations[slot] = 0f;
        _scales[slot] = Vector2.One;
        _depths[slot] = 0f;
        _worldMatrices[slot] = Matrix3x2.Identity;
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
    public ref Vector2 GetPositionRef(int slotIndex)
    {
        WorldAccessGuard.CheckWrite(_world, AccessToken);
        MarkDirty(slotIndex);
        return ref _positions[slotIndex];
    }

    /// <summary>Gets the local position by value.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Vector2 GetPosition(int slotIndex)
    {
        WorldAccessGuard.CheckRead(_world, AccessToken);
        return _positions[slotIndex];
    }

    /// <summary>Sets the local position and marks its hierarchy branch dirty.</summary>
    public void SetPosition(int slotIndex, Vector2 value)
    {
        WorldAccessGuard.CheckWrite(_world, AccessToken);
        _positions[slotIndex] = value;
        MarkDirty(slotIndex);
    }

    /// <summary>Gets the rotation ref.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref float GetRotationRef(int slotIndex)
    {
        WorldAccessGuard.CheckWrite(_world, AccessToken);
        MarkDirty(slotIndex);
        return ref _rotations[slotIndex];
    }

    /// <summary>Gets the local rotation by value.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float GetRotation(int slotIndex)
    {
        WorldAccessGuard.CheckRead(_world, AccessToken);
        return _rotations[slotIndex];
    }

    /// <summary>Sets the local rotation and marks its hierarchy branch dirty.</summary>
    public void SetRotation(int slotIndex, float value)
    {
        WorldAccessGuard.CheckWrite(_world, AccessToken);
        _rotations[slotIndex] = value;
        MarkDirty(slotIndex);
    }

    /// <summary>Gets the scale ref.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref Vector2 GetScaleRef(int slotIndex)
    {
        WorldAccessGuard.CheckWrite(_world, AccessToken);
        MarkDirty(slotIndex);
        return ref _scales[slotIndex];
    }

    /// <summary>Gets the local scale by value.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Vector2 GetScale(int slotIndex)
    {
        WorldAccessGuard.CheckRead(_world, AccessToken);
        return _scales[slotIndex];
    }

    /// <summary>Sets the local scale and marks its hierarchy branch dirty.</summary>
    public void SetScale(int slotIndex, Vector2 value)
    {
        WorldAccessGuard.CheckWrite(_world, AccessToken);
        _scales[slotIndex] = value;
        MarkDirty(slotIndex);
    }

    /// <summary>Gets the depth ref.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref float GetDepthRef(int slotIndex)
    {
        WorldAccessGuard.CheckWrite(_world, AccessToken);
        MarkDirty(slotIndex);
        return ref _depths[slotIndex];
    }

    /// <summary>Gets the local depth by value.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float GetDepth(int slotIndex)
    {
        WorldAccessGuard.CheckRead(_world, AccessToken);
        return _depths[slotIndex];
    }

    /// <summary>Sets the local depth and marks its hierarchy branch dirty.</summary>
    public void SetDepth(int slotIndex, float value)
    {
        WorldAccessGuard.CheckWrite(_world, AccessToken);
        _depths[slotIndex] = value;
        MarkDirty(slotIndex);
    }

    /// <summary>Gets the transform.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Transform2D GetTransform(int slotIndex)
    {
        WorldAccessGuard.CheckRead(_world, AccessToken);
        return new Transform2D(
            _positions[slotIndex],
            _rotations[slotIndex],
            _scales[slotIndex],
            _depths[slotIndex]);
    }

    /// <summary>Sets the transform.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetTransform(int slotIndex, in Transform2D value)
    {
        WorldAccessGuard.CheckWrite(_world, AccessToken);
        _positions[slotIndex] = value.Position;
        _rotations[slotIndex] = value.Rotation;
        _scales[slotIndex] = value.Scale;
        _depths[slotIndex] = value.Depth;
        MarkDirty(slotIndex);
    }

    /// <summary>Marks an entity and its descendants for world-matrix recomputation.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void MarkDirty(int slotIndex)
    {
        WorldAccessGuard.CheckWrite(_world, AccessToken);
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

    /// <summary>Releases all allocated entries and resets the storage.</summary>
    public void FreeAll()
    {
        int highWater = _registry.HighWaterSlot;
        Hierarchy.Clear(highWater);
        Array.Clear(_flags, 0, highWater);
        Array.Fill(_worldMatrices, Matrix3x2.Identity, 0, highWater);
        if (_ownsRegistry)
        {
            _registry.FreeAll();
        }
    }

    /// <summary>
    /// Computes the resolved two-dimensional world matrix for the specified entity slot.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Matrix3x2 GetWorldMatrix(int slotIndex)
    {
        WorldAccessGuard.CheckRead(_world, AccessToken);
        return ComputeWorldMatrix(slotIndex);
    }

    /// <summary>
    /// Recomputes derived <see cref="Matrix3x2"/> world matrices in parent-first order.
    /// Performs zero managed allocations.
    /// </summary>
    public void Propagate()
    {
        WorldAccessGuard.CheckWrite(_world, AccessToken);
        int highWater = _registry.HighWaterSlot;
        if (_rawTransformSpanAccessed)
        {
            for (int i = 0; i < highWater; i++)
            {
                if (!_registry.IsSlotActive(i) || _parentSlots[i] >= 0)
                {
                    continue;
                }

                _worldMatrices[i] = ComposeLocalMatrix(i);
                for (int child = Hierarchy.FirstChild(i); child >= 0; child = Hierarchy.NextDescendant(child))
                {
                    _worldMatrices[child] = ComposeLocalMatrix(child) * _worldMatrices[_parentSlots[child]];
                }
            }
            Array.Clear(_flags, 0, highWater);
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
                _worldMatrices[slot] = ComposeLocalMatrix(slot);
                if (parent >= 0)
                {
                    _worldMatrices[slot] *= _worldMatrices[parent];
                }
            }

            _propagationChanged[slot] = changed ? (byte)1 : (byte)0;
            _flags[slot] = 0;
        }
    }

    /// <summary>
    /// Shifts all active two-dimensional root entity positions by <paramref name="localShiftDelta"/> and updates cached world matrices with zero allocations.
    /// </summary>
    public void ShiftOrigin(Vector2 localShiftDelta)
    {
        WorldAccessGuard.CheckWrite(_world, AccessToken);
        if (localShiftDelta == Vector2.Zero)
        {
            return;
        }

        int highWater = _registry.HighWaterSlot;
        for (int i = 0; i < highWater; i++)
        {
            if (!_registry.IsSlotActive(i))
            {
                continue;
            }

            if (_parentSlots[i] < 0)
            {
                _positions[i] += localShiftDelta;
                MarkDirty(i);
            }
        }

        Propagate();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Matrix3x2 ComposeLocalMatrix(int slot) =>
        Matrix3x2.CreateScale(_scales[slot]) *
        Matrix3x2.CreateRotation(_rotations[slot]) *
        Matrix3x2.CreateTranslation(_positions[slot]);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Matrix3x2 ComputeWorldMatrix(int slot)
    {
        Matrix3x2 result = ComposeLocalMatrix(slot);
        int parent = _parentSlots[slot];
        while (parent >= 0)
        {
            result *= ComposeLocalMatrix(parent);
            parent = _parentSlots[parent];
        }
        return result;
    }
}
