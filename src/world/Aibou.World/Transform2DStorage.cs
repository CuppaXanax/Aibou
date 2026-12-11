using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Core.Math;

namespace Aibou.World;

/// <summary>
/// Provides statically provisioned Structure-of-Arrays (SoA) storage for two-dimensional entity transforms, parent-child hierarchies, and derived <see cref="Matrix3x2"/> world matrices.
/// </summary>
public sealed class Transform2DStorage : ISpatialStorage
{
    private const int MaxHierarchyDepth = 32;

    private readonly EntityRegistry _registry;
    private readonly bool _ownsRegistry;
    private readonly Vector2[] _positions;
    private readonly float[] _rotations;
    private readonly Vector2[] _scales;
    private readonly float[] _depths;
    private readonly int[] _parentSlots;
    private readonly Matrix3x2[] _worldMatrices;

    public int Capacity => _positions.Length;
    public int ActiveCount => _registry.ActiveCount;
    public int HighWaterSlot => _registry.HighWaterSlot;
    public Type AccessToken => typeof(Transform2DAccess);

    public Span<Vector2> Positions => _positions.AsSpan(0, _registry.HighWaterSlot);
    public Span<float> Rotations => _rotations.AsSpan(0, _registry.HighWaterSlot);
    public Span<Vector2> Scales => _scales.AsSpan(0, _registry.HighWaterSlot);
    public Span<float> Depths => _depths.AsSpan(0, _registry.HighWaterSlot);
    public Span<Matrix3x2> WorldMatrices => _worldMatrices.AsSpan(0, _registry.HighWaterSlot);

    public Transform2DStorage(int capacity = 4096)
        : this(new EntityRegistry(capacity), ownsRegistry: true)
    {
    }

    internal Transform2DStorage(EntityRegistry registry)
        : this(registry, ownsRegistry: false)
    {
    }

    private Transform2DStorage(EntityRegistry registry, bool ownsRegistry)
    {
        _registry = registry;
        _ownsRegistry = ownsRegistry;
        int capacity = registry.Capacity;

        _positions = new Vector2[capacity];
        _rotations = new float[capacity];
        _scales = new Vector2[capacity];
        _depths = new float[capacity];
        _parentSlots = new int[capacity];
        _worldMatrices = new Matrix3x2[capacity];

        for (int i = 0; i < capacity; i++)
        {
            _scales[i] = Vector2.One;
            _parentSlots[i] = -1;
            _worldMatrices[i] = Matrix3x2.Identity;
        }
    }

    public EntityId Allocate(in Transform2D initialLocal)
    {
        EntityId id = _registry.Allocate();
        int slot = id.SlotIndex;
        _positions[slot] = initialLocal.Position;
        _rotations[slot] = initialLocal.Rotation;
        _scales[slot] = initialLocal.Scale;
        _depths[slot] = initialLocal.Depth;
        _parentSlots[slot] = -1;
        _worldMatrices[slot] = ComposeLocalMatrix(slot);
        return id;
    }

    public void OnAllocated(int slot)
    {
        _positions[slot] = Vector2.Zero;
        _rotations[slot] = 0f;
        _scales[slot] = Vector2.One;
        _depths[slot] = 0f;
        _parentSlots[slot] = -1;
        _worldMatrices[slot] = Matrix3x2.Identity;
    }

    public void OnFreed(int slot)
    {
        int highWater = _registry.HighWaterSlot;
        for (int i = 0; i < highWater; i++)
        {
            if (_registry.IsSlotActive(i) && _parentSlots[i] == slot)
            {
                _parentSlots[i] = -1;
            }
        }
        _parentSlots[slot] = -1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsValid(EntityId id) => _registry.IsValid(id);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsRoot(EntityId id) => _registry.IsValid(id) && _parentSlots[id.SlotIndex] < 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref Vector2 GetPositionRef(int slotIndex) => ref _positions[slotIndex];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref float GetRotationRef(int slotIndex) => ref _rotations[slotIndex];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref Vector2 GetScaleRef(int slotIndex) => ref _scales[slotIndex];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref float GetDepthRef(int slotIndex) => ref _depths[slotIndex];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Transform2D GetTransform(int slotIndex) => new(
        _positions[slotIndex],
        _rotations[slotIndex],
        _scales[slotIndex],
        _depths[slotIndex]);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetTransform(int slotIndex, in Transform2D value)
    {
        _positions[slotIndex] = value.Position;
        _rotations[slotIndex] = value.Rotation;
        _scales[slotIndex] = value.Scale;
        _depths[slotIndex] = value.Depth;
    }

    public void SetParent(EntityId child, EntityId parent)
    {
        if (!_registry.IsValid(child)) return;
        int parentSlot = parent.IsValid && _registry.IsValid(parent) && parent.SlotIndex != child.SlotIndex
            ? parent.SlotIndex
            : -1;
        _parentSlots[child.SlotIndex] = parentSlot;
    }

    public void Free(EntityId id)
    {
        if (!_registry.IsValid(id)) return;
        OnFreed(id.SlotIndex);
        if (_ownsRegistry)
        {
            _registry.Free(id);
        }
    }

    public void FreeAll()
    {
        int highWater = _registry.HighWaterSlot;
        for (int i = 0; i < highWater; i++)
        {
            _parentSlots[i] = -1;
            _worldMatrices[i] = Matrix3x2.Identity;
        }
        if (_ownsRegistry)
        {
            _registry.FreeAll();
        }
    }

    /// <summary>
    /// Computes the resolved two-dimensional world matrix for the specified entity slot.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Matrix3x2 GetWorldMatrix(int slotIndex) => ComputeWorldMatrix(slotIndex);

    /// <summary>
    /// Recomputes derived <see cref="Matrix3x2"/> world matrices for all active slots using iterative parent chains.
    /// Performs zero managed allocations.
    /// </summary>
    public void Propagate()
    {
        int highWater = _registry.HighWaterSlot;
        for (int i = 0; i < highWater; i++)
        {
            if (!_registry.IsSlotActive(i)) continue;
            _worldMatrices[i] = ComputeWorldMatrix(i);
        }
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
        int depth = 0;
        while (parent >= 0 && depth < MaxHierarchyDepth)
        {
            result *= ComposeLocalMatrix(parent);
            parent = _parentSlots[parent];
            depth++;
        }
        return result;
    }
}
