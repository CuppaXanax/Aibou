using System.Runtime.CompilerServices;

namespace Aibou.World;

/// <summary>
/// Manages generational entity slot allocation, validation, and bulk reclamation independently of any spatial transform storage.
/// </summary>
public sealed class EntityRegistry
{
    private const byte FlagActive = 1 << 0;

    private readonly byte[] _flags;
    private readonly byte[] _generations;
    private readonly ulong[] _serials;
    private ulong _serial;
    internal EntityWorld? World { get; init; }
    private readonly int[] _freeList;

    private int _freeCount;
    private int _highWaterSlot;

    /// <summary>Gets the capacity.</summary>
    public int Capacity => _flags.Length;
    /// <summary>Gets the active count.</summary>
    public int ActiveCount => _flags.Length - _freeCount;
    /// <summary>Gets the high water slot.</summary>
    public int HighWaterSlot => _highWaterSlot;

    /// <summary>Initializes a new instance of <see cref="EntityRegistry"/>.</summary>
    public EntityRegistry(int capacity = 4096)
    {
        _flags = new byte[capacity];
        _generations = new byte[capacity];
        _serials = new ulong[capacity];
        _freeList = new int[capacity];

        for (int i = 0; i < capacity; i++)
        {
            _generations[i] = 1;
            _freeList[i] = capacity - 1 - i;
        }
        _freeCount = capacity;
        _highWaterSlot = 0;
    }

    /// <summary>Allocates a generational entity identifier; throws <see cref="InvalidOperationException"/> when the registry reaches capacity.</summary>
    public EntityId Allocate()
    {
        using var lane = World?.EnterMutation();
        if (_freeCount == 0)
        {
            throw new InvalidOperationException($"EntityRegistry capacity ({_flags.Length}) exhausted.");
        }

        int slot = _freeList[--_freeCount];
        byte gen = _generations[slot];
        _flags[slot] = FlagActive;
        _serials[slot] = checked(++_serial);

        if (slot + 1 > _highWaterSlot)
        {
            _highWaterSlot = slot + 1;
        }

        return new EntityId(slot, gen);
    }

    /// <summary>Determines whether this instance is valid.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsValid(EntityId id) =>
        id.IsValid && id.SlotIndex < _flags.Length && _generations[id.SlotIndex] == id.Generation && (_flags[id.SlotIndex] & FlagActive) != 0;

    /// <summary>Captures the lifetime of a currently live entity for use across suspension.</summary>
    public EntityLifetime GetLifetime(EntityId id) => IsValid(id)
        ? new(id, _serials[id.SlotIndex])
        : throw new InvalidOperationException("Cannot capture a retired entity.");

    /// <summary>Checks both the compact identifier and its allocation serial.</summary>
    public bool IsAlive(EntityLifetime lifetime) =>
        IsValid(lifetime.Id) && _serials[lifetime.Id.SlotIndex] == lifetime.Serial;

    /// <summary>Determines whether this instance is slot active.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsSlotActive(int slotIndex) =>
        (uint)slotIndex < (uint)_flags.Length && (_flags[slotIndex] & FlagActive) != 0;

    /// <summary>Attempts to get live ID.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetLiveId(int slotIndex, out EntityId id)
    {
        if ((uint)slotIndex < (uint)_flags.Length && (_flags[slotIndex] & FlagActive) != 0)
        {
            id = new EntityId(slotIndex, _generations[slotIndex]);
            return true;
        }
        id = EntityId.Invalid;
        return false;
    }

    /// <summary>Releases the live entity slot and advances its generation so stale identifiers no longer resolve.</summary>
    public void Free(EntityId id)
    {
        using var lane = World?.EnterMutation();
        if (!IsValid(id))
        {
            return;
        }

        int slot = id.SlotIndex;
        _flags[slot] = 0;
        byte nextGen = (byte)(_generations[slot] + 1);
        if (nextGen == 0)
        {
            nextGen = 1;
        }

        _generations[slot] = nextGen;
        _freeList[_freeCount++] = slot;
    }

    /// <summary>
    /// Releases all active entity slots in O(capacity) time while advancing generations for every previously active slot.
    /// </summary>
    public void FreeAll()
    {
        using var lane = World?.EnterMutation();
        int cap = _flags.Length;
        for (int i = 0; i < _highWaterSlot; i++)
        {
            if ((_flags[i] & FlagActive) != 0)
            {
                byte nextGen = (byte)(_generations[i] + 1);
                if (nextGen == 0)
                {
                    nextGen = 1;
                }

                _generations[i] = nextGen;
            }
            _flags[i] = 0;
        }

        for (int i = 0; i < cap; i++)
        {
            _freeList[i] = cap - 1 - i;
        }
        _freeCount = cap;
        _highWaterSlot = 0;
    }
}
