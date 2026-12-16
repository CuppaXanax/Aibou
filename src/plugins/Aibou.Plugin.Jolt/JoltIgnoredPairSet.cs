using System.Collections.Concurrent;

namespace Aibou.Plugin.Jolt;

/// <summary>
/// Thread-safe, zero-allocation lookup set of canonical Jolt body-ID pairs whose mutual collisions are suppressed.
/// </summary>
internal sealed class JoltIgnoredPairSet
{
    private readonly ConcurrentDictionary<ulong, byte> _pairs = new();
    private volatile int _count;

    public bool IsEmpty => _count == 0;

    public static ulong PackPair(uint idA, uint idB) =>
        idA <= idB ? ((ulong)idA << 32) | idB : ((ulong)idB << 32) | idA;

    public void SetIgnored(uint idA, uint idB, bool ignore)
    {
        if (idA == 0 || idB == 0 || idA == idB)
        {
            return;
        }

        ulong key = PackPair(idA, idB);
        if (ignore)
        {
            if (_pairs.TryAdd(key, 0))
            {
                Interlocked.Increment(ref _count);
            }
        }
        else
        {
            if (_pairs.TryRemove(key, out _))
            {
                Interlocked.Decrement(ref _count);
            }
        }
    }

    public bool IsIgnored(uint idA, uint idB)
    {
        if (_count == 0 || idA == 0 || idB == 0)
        {
            return false;
        }

        return _pairs.ContainsKey(PackPair(idA, idB));
    }

    public void RemoveAllForBody(uint bodyId)
    {
        if (_count == 0 || bodyId == 0)
        {
            return;
        }

        foreach (var kv in _pairs)
        {
            uint a = (uint)(kv.Key >> 32);
            uint b = (uint)(kv.Key & 0xFFFFFFFFu);
            if ((a == bodyId || b == bodyId) && _pairs.TryRemove(kv.Key, out _))
            {
                Interlocked.Decrement(ref _count);
            }
        }
    }

    public void Clear()
    {
        _pairs.Clear();
        _count = 0;
    }
}
