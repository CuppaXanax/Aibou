namespace Aibou.Drawing;

/// <summary>Bounded least-recently-used cache of tessellated display-list path geometry.</summary>
public sealed class DrawingDisplayListCache : IDisposable
{
    internal sealed class ReplayEntry(int commandCount)
    {
        internal DrawingPath?[] Paths { get; } = new DrawingPath?[commandCount];
        internal DrawingMesh2D?[] FillMeshes { get; } = new DrawingMesh2D?[commandCount];
        internal DrawingMesh2D?[] StrokeMeshes { get; } = new DrawingMesh2D?[commandCount];
    }

    private sealed class CacheEntry(DrawingDisplayList list, ReplayEntry replayEntry)
    {
        public DrawingDisplayList List { get; } = list;
        public ReplayEntry ReplayEntry { get; } = replayEntry;
        public LinkedListNode<CacheEntry>? Node { get; set; }
    }

    private readonly Dictionary<DrawingDisplayList, CacheEntry> _entries = [];
    private readonly LinkedList<CacheEntry> _mostRecentFirst = [];
    private int _maxEntries = 64;
    private bool _disposed;

    /// <summary>Gets or sets the maximum number of display lists retained by this cache.</summary>
    public int MaxEntries
    {
        get => _maxEntries;
        set
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _maxEntries = value;
            TrimToCapacity();
        }
    }

    /// <summary>Gets the number of display-list replay cache hits.</summary>
    public long CacheHits { get; private set; }

    /// <summary>Gets the number of display-list replay cache misses.</summary>
    public long CacheMisses { get; private set; }

    /// <summary>Gets the number of fill or stroke tessellations performed while building cache entries.</summary>
    public long TessellationCount { get; private set; }

    /// <summary>Gets the number of retained display lists.</summary>
    public int EntryCount => _entries.Count;

    /// <summary>Removes the cached geometry for <paramref name="displayList"/>, if present.</summary>
    /// <returns><see langword="true"/> if an entry was removed.</returns>
    public bool Evict(DrawingDisplayList displayList)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(displayList);
        if (!_entries.Remove(displayList, out CacheEntry? entry))
        {
            return false;
        }

        _mostRecentFirst.Remove(entry.Node!);
        return true;
    }

    /// <summary>Removes all cached display-list geometry.</summary>
    public void Clear()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _entries.Clear();
        _mostRecentFirst.Clear();
    }

    /// <summary>Releases all cached geometry and prevents further use of this cache.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _entries.Clear();
        _mostRecentFirst.Clear();
    }

    internal ReplayEntry? BeginReplay(DrawingDisplayList displayList)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_entries.TryGetValue(displayList, out CacheEntry? existing))
        {
            CacheHits++;
            LinkedListNode<CacheEntry> node = existing.Node!;
            _mostRecentFirst.Remove(node);
            _mostRecentFirst.AddFirst(node);
            return existing.ReplayEntry;
        }

        CacheMisses++;
        if (_maxEntries == 0)
        {
            return null;
        }

        ReplayEntry replayEntry = new(displayList.CommandCount);
        for (int i = 0; i < displayList.CommandCount; i++)
        {
            DrawingCommand command = displayList.GetCommand(i);
            DrawingPath? path = command.CreateTessellatedPath();
            if (path is null)
            {
                continue;
            }

            replayEntry.Paths[i] = path;
            if (command.UsesStrokeGeometry)
            {
                replayEntry.StrokeMeshes[i] = DrawingPathTessellator.TessellateStroke(path, command.Stroke!);
            }
            else
            {
                replayEntry.FillMeshes[i] = DrawingPathTessellator.TessellateFill(path);
            }
            TessellationCount++;
        }

        CacheEntry entry = new(displayList, replayEntry);
        entry.Node = _mostRecentFirst.AddFirst(entry);
        _entries.Add(displayList, entry);
        TrimToCapacity();
        return replayEntry;
    }

    internal static DrawingPath? GetPath(ReplayEntry? entry, int commandIndex) =>
        entry is null ? null : entry.Paths[commandIndex];

    internal static DrawingMesh2D? GetMesh(ReplayEntry? entry, int commandIndex, bool strokeGeometry)
    {
        if (entry is null)
        {
            return null;
        }

        return strokeGeometry ? entry.StrokeMeshes[commandIndex] : entry.FillMeshes[commandIndex];
    }

    private void TrimToCapacity()
    {
        while (_entries.Count > _maxEntries)
        {
            LinkedListNode<CacheEntry> last = _mostRecentFirst.Last!;
            _mostRecentFirst.RemoveLast();
            _entries.Remove(last.Value.List);
        }
    }
}
