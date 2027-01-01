using System.Runtime.CompilerServices;

namespace Aibou.World;

/// <summary>
/// Stores unmanaged component data in a dense, contiguous array indexed by lazily allocated sparse pages.
/// Supports O(1) insertion, lookup, and swap-and-pop removal, and exposes direct <see cref="Span{T}"/> access for cache-friendly batch processing without managed allocations.
/// </summary>
public sealed class ComponentTable<T> : IComponentTable where T : unmanaged
{
    private const int PageShift = 10;
    private const int PageSize = 1 << PageShift;
    private const int PageMask = PageSize - 1;
    private readonly int[]?[] _pages;
    private readonly int _capacity;
    private readonly EntityRegistry? _registry;
    private readonly EntityWorld? _world;
    private EntityId[] _denseEntities;
    private T[] _denseValues;
    private int _count;
    private long _structuralVersion;

    internal long StructuralVersion => _structuralVersion;
    long IComponentTable.StructuralVersion => _structuralVersion;
    Type IComponentTable.ComponentType => typeof(T);
    int IComponentTable.ComponentSize => Unsafe.SizeOf<T>();
    object IComponentTable.GetBoxed(EntityId id) => GetReadOnlyRef(id);

    /// <summary>Gets the number of entities that currently have a component in this table.</summary>
    public int Count
    {
        get
        {
            WorldAccessGuard.CheckRead(_world, typeof(T));
            return _count;
        }
    }
    /// <summary>Gets the live component values in dense storage order; each value corresponds to the entity at the same index in <see cref="Entities"/>.</summary>
    public Span<T> Values
    {
        get
        {
            WorldAccessGuard.CheckWrite(_world, typeof(T));
            return _denseValues.AsSpan(0, _count);
        }
    }
    /// <summary>Gets the live component values as a read-only span in dense storage order.</summary>
    public ReadOnlySpan<T> ReadOnlyValues
    {
        get
        {
            WorldAccessGuard.CheckRead(_world, typeof(T));
            return _denseValues.AsSpan(0, _count);
        }
    }
    /// <summary>Gets entity identifiers in the same dense order as <see cref="Values"/>.</summary>
    public ReadOnlySpan<EntityId> Entities
    {
        get
        {
            WorldAccessGuard.CheckRead(_world, typeof(T));
            return _denseEntities.AsSpan(0, _count);
        }
    }

    /// <summary>
    /// Gets or sets a callback invoked when a component is removed via <see cref="Remove"/>, entity destruction, or table reset.
    /// Not invoked when <see cref="Set"/> overwrites an existing component value on the same entity.
    /// </summary>
    public ComponentRemovedHandler<T>? Removed { get; set; }

    /// <summary>Initializes a new instance of <see cref="ComponentTable{T}"/>.</summary>
    public ComponentTable(int maxEntities, int initialDenseCapacity = 1024)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxEntities);
        _capacity = maxEntities;
        _pages = new int[(int)(((uint)maxEntities + PageMask) >> PageShift)][];
        int cap = System.Math.Min(maxEntities, System.Math.Max(16, initialDenseCapacity));
        _denseEntities = new EntityId[cap];
        _denseValues = new T[cap];
    }

    internal ComponentTable(EntityRegistry registry, EntityWorld world) : this(registry.Capacity)
    {
        _registry = registry;
        _world = world;
    }

    // One-based dense indices keep untouched and cleared entries zero.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Find(int slot)
    {
        if ((uint)slot >= (uint)_capacity)
        {
            return -1;
        }
        var page = _pages[slot >> PageShift];
        return page is null ? -1 : page[slot & PageMask] - 1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void UpdateIndex(int slot, int index)
    {
        var page = _pages[slot >> PageShift] ?? throw new InvalidOperationException($"Missing component page for slot {slot}.");
        page[slot & PageMask] = index + 1;
    }

    /// <summary>Reports whether this entity has the requested component.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Has(EntityId id)
    {
        WorldAccessGuard.CheckRead(_world, typeof(T));
        int denseIdx = Find(id.SlotIndex);
        return denseIdx >= 0 && _denseEntities[denseIdx] == id;
    }

    /// <summary>Returns a mutable reference to the component value; throws <see cref="InvalidOperationException"/> if the entity has no matching component.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref T GetRef(EntityId id)
    {
        WorldAccessGuard.CheckWrite(_world, typeof(T));
        int denseIdx = Find(id.SlotIndex);
        if (denseIdx < 0 || _denseEntities[denseIdx] != id)
        {
            throw new InvalidOperationException($"Entity {id} does not have component {typeof(T).Name}.");
        }

        return ref _denseValues[denseIdx];
    }

    /// <summary>Returns a read-only reference to the component value; throws if the entity has no matching component.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref readonly T GetReadOnlyRef(EntityId id)
    {
        WorldAccessGuard.CheckRead(_world, typeof(T));
        int denseIdx = Find(id.SlotIndex);
        if (denseIdx < 0 || _denseEntities[denseIdx] != id)
        {
            throw new InvalidOperationException($"Entity {id} does not have component {typeof(T).Name}.");
        }

        return ref _denseValues[denseIdx];
    }

    /// <summary>Sets the component value for this entity.</summary>
    /// <exception cref="InvalidOperationException">The ID is invalid, stale in the owning world or conflicts with a stored generation.</exception>
    public void Set(EntityId id, in T value)
    {
        WorldAccessGuard.CheckWrite(_world, typeof(T));
        int slot = id.SlotIndex;
        if (!id.IsValid || slot >= _capacity || (_registry is not null && !_registry.IsValid(id)))
        {
            throw new InvalidOperationException($"Cannot assign a component to invalid entity {id}.");
        }

        using var lane = SystemOutput.Current?.Access is null ? _world?.EnterMutation() : null;
        int denseIdx = Find(slot);
        if (denseIdx >= 0)
        {
            if (_denseEntities[denseIdx] != id)
            {
                throw new InvalidOperationException($"Slot {slot} belongs to another generation.");
            }
            _denseValues[denseIdx] = value;
            return;
        }

        using var structure = _world?.EnterMutation();
        var page = _pages[slot >> PageShift] ??= new int[PageSize];
        if (_count == _denseValues.Length)
        {
            int newCap = System.Math.Min(_capacity, _denseValues.Length * 2);
            Array.Resize(ref _denseEntities, newCap);
            Array.Resize(ref _denseValues, newCap);
        }

        int idx = _count++;
        page[slot & PageMask] = idx + 1;
        _denseEntities[idx] = id;
        _denseValues[idx] = value;
        _structuralVersion++;
    }

    /// <summary>Removes this entity's component of the requested type, if present.</summary>
    public bool Remove(EntityId id)
    {
        WorldAccessGuard.CheckWrite(_world, typeof(T));
        using var lane = _world?.EnterMutation();
        int slot = id.SlotIndex;
        int denseIdx = Find(slot);
        if (denseIdx < 0 || _denseEntities[denseIdx] != id)
        {
            return false;
        }

        RemoveAtSlot(slot, denseIdx);
        return true;
    }

    void IComponentTable.OnEntityDestroyed(int slotIndex)
    {
        int denseIdx = Find(slotIndex);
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
        _structuralVersion++;
        if (denseIdx != lastIdx)
        {
            EntityId movedEntity = _denseEntities[lastIdx];
            _denseEntities[denseIdx] = movedEntity;
            _denseValues[denseIdx] = _denseValues[lastIdx];
            UpdateIndex(movedEntity.SlotIndex, denseIdx);
        }
        UpdateIndex(slot, -1);

        Removed?.Invoke(removedEntity, ref removedValue);
    }

    void IComponentTable.Clear()
    {
        if (_count != 0)
        {
            _structuralVersion++;
        }
        var handler = Removed;
        if (handler is not null)
        {
            for (int i = 0; i < _count; i++)
            {
                handler(_denseEntities[i], ref _denseValues[i]);
            }
        }
        for (int i = 0; i < _count; i++)
        {
            UpdateIndex(_denseEntities[i].SlotIndex, -1);
        }
        _count = 0;
    }
}
