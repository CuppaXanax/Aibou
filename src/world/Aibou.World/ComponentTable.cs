using System.Runtime.CompilerServices;

namespace Aibou.World;

/// <summary>
/// Stores unmanaged component data in a dense, contiguous array indexed by a sparse entity lookup table.
/// Supports O(1) insertion, lookup, and swap-and-pop removal, and exposes direct <see cref="Span{T}"/> access for cache-friendly batch processing without managed allocations.
/// </summary>
public sealed class ComponentTable<T> : IComponentTable where T : unmanaged
{
    private readonly int[] _sparse;
    private EntityId[] _denseEntities;
    private T[] _denseValues;
    private int _count;

    /// <summary>Gets the number of entities that currently have a component in this table.</summary>
    public int Count => _count;
    /// <summary>Gets the live component values in dense storage order; each value corresponds to the entity at the same index in <see cref="Entities"/>.</summary>
    public Span<T> Values => _denseValues.AsSpan(0, _count);
    /// <summary>Gets entity identifiers in the same dense order as <see cref="Values"/>.</summary>
    public ReadOnlySpan<EntityId> Entities => _denseEntities.AsSpan(0, _count);

    /// <summary>
    /// Gets or sets a callback invoked when a component is removed via <see cref="Remove"/>, entity destruction, or table reset.
    /// Not invoked when <see cref="Set"/> overwrites an existing component value on the same entity.
    /// </summary>
    public ComponentRemovedHandler<T>? Removed { get; set; }

    /// <summary>Initializes a new instance of <see cref="ComponentTable{T}"/>.</summary>
    public ComponentTable(int maxEntities, int initialDenseCapacity = 1024)
    {
        _sparse = new int[maxEntities];
        Array.Fill(_sparse, -1);
        int cap = System.Math.Min(maxEntities, System.Math.Max(16, initialDenseCapacity));
        _denseEntities = new EntityId[cap];
        _denseValues = new T[cap];
    }

    /// <summary>Reports whether this entity has the requested component.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Has(EntityId id)
    {
        int slot = id.SlotIndex;
        if ((uint)slot >= (uint)_sparse.Length)
        {
            return false;
        }

        int denseIdx = _sparse[slot];
        return denseIdx >= 0 && _denseEntities[denseIdx] == id;
    }

    /// <summary>Returns a mutable reference to the component value; throws <see cref="InvalidOperationException"/> if the entity has no matching component.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref T GetRef(EntityId id)
    {
        int denseIdx = _sparse[id.SlotIndex];
        if (denseIdx < 0 || _denseEntities[denseIdx] != id)
        {
            throw new InvalidOperationException($"Entity {id} does not have component {typeof(T).Name}.");
        }

        return ref _denseValues[denseIdx];
    }

    /// <summary>Sets the component value for this entity.</summary>
    public void Set(EntityId id, in T value)
    {
        int slot = id.SlotIndex;
        int denseIdx = _sparse[slot];
        if (denseIdx >= 0)
        {
            _denseEntities[denseIdx] = id;
            _denseValues[denseIdx] = value;
            return;
        }

        if (_count == _denseValues.Length)
        {
            int newCap = System.Math.Min(_sparse.Length, _denseValues.Length * 2);
            Array.Resize(ref _denseEntities, newCap);
            Array.Resize(ref _denseValues, newCap);
        }

        int idx = _count++;
        _sparse[slot] = idx;
        _denseEntities[idx] = id;
        _denseValues[idx] = value;
    }

    /// <summary>Removes this entity's component of the requested type, if present.</summary>
    public bool Remove(EntityId id)
    {
        int slot = id.SlotIndex;
        if ((uint)slot >= (uint)_sparse.Length)
        {
            return false;
        }

        int denseIdx = _sparse[slot];
        if (denseIdx < 0 || _denseEntities[denseIdx] != id)
        {
            return false;
        }

        RemoveAtSlot(slot, denseIdx);
        return true;
    }

    void IComponentTable.OnEntityDestroyed(int slotIndex)
    {
        if ((uint)slotIndex >= (uint)_sparse.Length)
        {
            return;
        }

        int denseIdx = _sparse[slotIndex];
        if (denseIdx >= 0)
        {
            RemoveAtSlot(slotIndex, denseIdx);
        }
    }

    private void RemoveAtSlot(int slot, int denseIdx)
    {
        EntityId removedEntity = _denseEntities[denseIdx];
        T removedValue = _denseValues[denseIdx];

        int lastIdx = --_count;
        if (denseIdx != lastIdx)
        {
            EntityId movedEntity = _denseEntities[lastIdx];
            _denseEntities[denseIdx] = movedEntity;
            _denseValues[denseIdx] = _denseValues[lastIdx];
            _sparse[movedEntity.SlotIndex] = denseIdx;
        }
        _sparse[slot] = -1;

        Removed?.Invoke(removedEntity, ref removedValue);
    }

    void IComponentTable.Clear()
    {
        var handler = Removed;
        if (handler is not null)
        {
            for (int i = 0; i < _count; i++)
            {
                handler(_denseEntities[i], ref _denseValues[i]);
            }
        }
        Array.Fill(_sparse, -1);
        _count = 0;
    }
}
