using System.Collections.Concurrent;

namespace Aibou.Content;

internal sealed class ContentResidency
{
    internal object Gate { get; } = new();
    private readonly ConcurrentDictionary<uint, long> _lastUsedFrame = new();
    private readonly ConcurrentDictionary<uint, int> _references = new();

    internal void Touch(uint id, ulong frame) => _lastUsedFrame[id] = (long)frame;
    internal KeyValuePair<uint, long>[] GetLruCandidates() => _lastUsedFrame.OrderBy(pair => pair.Value).ToArray();
    internal bool IsPinned(uint id) => _references.TryGetValue(id, out int count) && count > 0;
    internal void Retain(uint id) => _references.AddOrUpdate(id, 1, static (_, count) => checked(count + 1));

    internal bool Release(uint id)
    {
        while (_references.TryGetValue(id, out int count))
        {
            if (count <= 0)
            {
                return false;
            }

            if (count == 1)
            {
                if (_references.TryRemove(new KeyValuePair<uint, int>(id, count)))
                {
                    return true;
                }
            }
            else if (_references.TryUpdate(id, count - 1, count))
            {
                return true;
            }
        }
        return false;
    }

    internal void Remove(uint id)
    {
        _lastUsedFrame.TryRemove(id, out _);
        _references.TryRemove(id, out _);
    }

    internal void Clear()
    {
        _lastUsedFrame.Clear();
        _references.Clear();
    }
}
