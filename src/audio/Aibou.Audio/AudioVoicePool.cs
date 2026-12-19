using System.Numerics;

namespace Aibou.Audio;

/// <summary>
/// Manages a fixed-capacity pool of audio playback voice slots with generation validation and steal-oldest eviction.
/// All steady-state slot operations allocate zero managed bytes.
/// </summary>
public sealed class AudioVoicePool
{
    private readonly Slot[] _slots;
    private readonly AudioListener[] _listeners = new AudioListener[AudioListenerSelector.MaxListeners];
    private int _listenerCount = 1;
    private ulong _sequence;

    /// <summary>
    /// Gets the maximum number of concurrent voices in this pool.
    /// </summary>
    public int Capacity => _slots.Length;

    /// <summary>
    /// Gets the current number of active voices in the pool.
    /// </summary>
    public int ActiveCount { get; private set; }

    /// <summary>
    /// Gets the cumulative number of active voices evicted by the steal-oldest policy.
    /// </summary>
    public int StolenCount { get; private set; }

    /// <summary>
    /// Initializes a new instance of the <see cref="AudioVoicePool"/> class.
    /// </summary>
    public AudioVoicePool(int capacity = 32)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _slots = new Slot[capacity];
        for (int i = 0; i < capacity; i++)
        {
            _slots[i].Generation = 1;
        }

        _listeners[0] = new AudioListener(Vector3.Zero, Quaternion.Identity);
    }

    /// <summary>
    /// Acquires a free voice slot or steals the oldest active slot when the pool is full.
    /// </summary>
    public VoiceHandle Acquire(SoundHandle sound, in AudioPlayParams parameters, out int slotIndex, out bool stolen)
    {
        int chosen = -1;
        for (int i = 0; i < _slots.Length; i++)
        {
            if (!_slots[i].Active)
            {
                chosen = i;
                break;
            }
        }

        stolen = false;
        if (chosen < 0)
        {
            stolen = true;
            ulong oldestSeq = ulong.MaxValue;
            chosen = 0;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i].StartSequence < oldestSeq)
                {
                    oldestSeq = _slots[i].StartSequence;
                    chosen = i;
                }
            }

            BumpGeneration(chosen);
            StolenCount++;
        }
        else
        {
            ActiveCount++;
        }

        ref Slot slot = ref _slots[chosen];
        slot.Active = true;
        slot.Sound = sound;
        slot.Params = parameters;
        slot.Position = parameters.Position;
        slot.ListenerIndex = parameters.Spatial
            ? AudioListenerSelector.SelectNearest(_listeners.AsSpan(0, _listenerCount), slot.Position)
            : 0;
        slot.StartSequence = ++_sequence;

        slotIndex = chosen;
        return VoiceHandle.Create(chosen, slot.Generation);
    }

    /// <summary>
    /// Validates <paramref name="voice"/> and outputs its backing slot index if active.
    /// </summary>
    public bool TryGetSlot(VoiceHandle voice, out int slotIndex)
    {
        if (!voice.IsValid)
        {
            slotIndex = -1;
            return false;
        }

        int idx = voice.SlotIndex;
        if ((uint)idx >= (uint)_slots.Length)
        {
            slotIndex = -1;
            return false;
        }

        ref Slot slot = ref _slots[idx];
        if (!slot.Active || slot.Generation != voice.Generation)
        {
            slotIndex = -1;
            return false;
        }

        slotIndex = idx;
        return true;
    }

    /// <summary>
    /// Updates the stored 3D world position for an active voice.
    /// </summary>
    public bool TrySetPosition(VoiceHandle voice, Vector3 position, out int slotIndex)
    {
        if (!TryGetSlot(voice, out slotIndex))
        {
            return false;
        }

        _slots[slotIndex].Position = position;
        if (_slots[slotIndex].Params.Spatial)
        {
            _slots[slotIndex].ListenerIndex = AudioListenerSelector.SelectWithHysteresis(
                _listeners.AsSpan(0, _listenerCount),
                position,
                _slots[slotIndex].ListenerIndex);
        }
        return true;
    }

    /// <summary>
    /// Copies a validated listener set and updates listener selection for every active spatial voice without allocating.
    /// </summary>
    /// <exception cref="ArgumentException">The span does not contain between one and four listeners.</exception>
    public void SetListeners(ReadOnlySpan<AudioListener> listeners)
    {
        AudioListenerSelector.ValidateListenerCount(listeners);
        _listenerCount = listeners.Length;
        for (int i = 0; i < listeners.Length; i++)
        {
            AudioListener listener = listeners[i];
            _listeners[i] = listener with { Rotation = AudioListenerSelector.NormalizeRotation(listener.Rotation) };
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            ref Slot slot = ref _slots[i];
            if (slot.Active && slot.Params.Spatial)
            {
                slot.ListenerIndex = AudioListenerSelector.SelectWithHysteresis(
                    _listeners.AsSpan(0, _listenerCount),
                    slot.Position,
                    slot.ListenerIndex);
            }
        }
    }

    /// <summary>
    /// Gets an active spatial voice's source position in its selected listener's local space.
    /// </summary>
    public bool TryGetListenerSpacePosition(int slotIndex, out Vector3 position)
    {
        if ((uint)slotIndex >= (uint)_slots.Length ||
            !_slots[slotIndex].Active ||
            !_slots[slotIndex].Params.Spatial)
        {
            position = default;
            return false;
        }

        ref readonly Slot slot = ref _slots[slotIndex];
        position = AudioListenerSelector.ToListenerSpace(_listeners[slot.ListenerIndex], slot.Position);
        return true;
    }

    /// <summary>
    /// Reads the stored 3D world position of an active voice.
    /// </summary>
    public bool TryGetPosition(VoiceHandle voice, out Vector3 position)
    {
        if (!TryGetSlot(voice, out int idx))
        {
            position = default;
            return false;
        }

        position = _slots[idx].Position;
        return true;
    }

    /// <summary>
    /// Reads the stored playback parameters of an active slot by index.
    /// </summary>
    public bool TryGetSlotState(int slotIndex, out SoundHandle sound, out AudioPlayParams parameters, out Vector3 position)
    {
        if ((uint)slotIndex >= (uint)_slots.Length || !_slots[slotIndex].Active)
        {
            sound = SoundHandle.Invalid;
            parameters = default;
            position = default;
            return false;
        }

        ref readonly Slot slot = ref _slots[slotIndex];
        sound = slot.Sound;
        parameters = slot.Params;
        position = slot.Position;
        return true;
    }

    /// <summary>
    /// Releases an active voice handle and invalidates all existing copies of that handle.
    /// </summary>
    public bool Release(VoiceHandle voice, out int slotIndex)
    {
        if (!TryGetSlot(voice, out slotIndex))
        {
            return false;
        }

        ReleaseSlot(slotIndex);
        return true;
    }

    /// <summary>
    /// Releases a voice slot by index if active.
    /// </summary>
    public void ReleaseSlot(int slotIndex)
    {
        if ((uint)slotIndex >= (uint)_slots.Length || !_slots[slotIndex].Active)
        {
            return;
        }

        _slots[slotIndex].Active = false;
        _slots[slotIndex].Sound = SoundHandle.Invalid;
        BumpGeneration(slotIndex);
        ActiveCount--;
    }

    /// <summary>
    /// Releases all active voices and bumps their generations.
    /// </summary>
    public void ReleaseAll()
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].Active)
            {
                _slots[i].Active = false;
                _slots[i].Sound = SoundHandle.Invalid;
                BumpGeneration(i);
            }
        }
        ActiveCount = 0;
    }

    private void BumpGeneration(int index)
    {
        ushort next = (ushort)(_slots[index].Generation + 1);
        _slots[index].Generation = next == 0 ? (ushort)1 : next;
    }

    private struct Slot
    {
        public bool Active;
        public ushort Generation;
        public SoundHandle Sound;
        public AudioPlayParams Params;
        public Vector3 Position;
        public int ListenerIndex;
        public ulong StartSequence;
    }
}
