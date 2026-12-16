using System.Runtime.CompilerServices;

namespace Aibou.Drawing;

/// <summary>A bounded least-recently-used cache for scaled glyph outlines and coverage data.</summary>
public sealed class DrawingGlyphCache : IDisposable
{
    private static readonly ConditionalWeakTable<IDrawingFontFace, FaceIdentity> FaceIdentities = new();
#pragma warning disable AIBOU012 // The shared weak identity table needs unique face IDs across caches, issued by Interlocked.
    private static int _nextFaceId;
#pragma warning restore AIBOU012
    private readonly Dictionary<GlyphKey, LinkedListNode<CacheEntry>> _entries = [];
    private readonly LinkedList<CacheEntry> _lru = [];
    private bool _disposed;

    /// <summary>Creates a glyph cache with a maximum entry count.</summary>
    public DrawingGlyphCache(int maxEntries = 512)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEntries);
        MaxEntries = maxEntries;
    }

    /// <summary>Gets the maximum number of glyph entries retained.</summary>
    public int MaxEntries { get; }
    /// <summary>Gets the number of successful cached lookups.</summary>
    public long CacheHits { get; private set; }
    /// <summary>Gets the number of uncached lookups.</summary>
    public long CacheMisses { get; private set; }
    /// <summary>Gets the number of currently cached glyph entries.</summary>
    public int Count => _entries.Count;

    /// <summary>Gets a cached outline, creating it at the cache's quantized font size on a cache miss.</summary>
    public DrawingPath? GetOrCreateOutline(IDrawingFontFace fontFace, uint glyphId, float fontSize, Func<float, DrawingPath?> create)
    {
        ArgumentNullException.ThrowIfNull(fontFace);
        ArgumentNullException.ThrowIfNull(create);
        ThrowIfDisposed();
        GlyphKey key = CreateKey(fontFace, glyphId, fontSize);
        if (TryGetEntry(key, out CacheEntry? entry))
        {
            if (entry.HasOutline)
            {
                return entry.Outline;
            }

            entry.Outline = create(QuantizedSize(key));
            entry.HasOutline = true;
            return entry.Outline;
        }
        DrawingPath? path = create(QuantizedSize(key));
        Store(key, path, null, hasOutline: true, mesh: null, hasMesh: false);
        return path;
    }

    /// <summary>Gets a cached tessellated fill mesh, creating it on a cache miss.</summary>
    public DrawingMesh2D? GetOrCreateMesh(IDrawingFontFace fontFace, uint glyphId, float fontSize, Func<DrawingMesh2D?> create)
    {
        ArgumentNullException.ThrowIfNull(fontFace);
        ArgumentNullException.ThrowIfNull(create);
        ThrowIfDisposed();
        GlyphKey key = CreateKey(fontFace, glyphId, fontSize);
        if (TryGetEntry(key, out CacheEntry? entry))
        {
            if (entry.HasMesh)
            {
                return entry.Mesh;
            }

            entry.Mesh = create();
            entry.HasMesh = true;
            return entry.Mesh;
        }
        DrawingMesh2D? mesh = create();
        Store(key, null, null, hasOutline: false, mesh: mesh, hasMesh: true);
        return mesh;
    }

    /// <summary>Looks up a cached outline without creating it.</summary>
    public bool TryGetOutline(IDrawingFontFace fontFace, uint glyphId, float fontSize, out DrawingPath? outline)
    {
        ArgumentNullException.ThrowIfNull(fontFace);
        ThrowIfDisposed();
        if (TryGetEntry(CreateKey(fontFace, glyphId, fontSize), out CacheEntry? entry) &&
            entry.HasOutline && entry.Outline is not null)
        {
            outline = entry.Outline;
            return true;
        }
        outline = null;
        return false;
    }

    /// <summary>Stores an immutable copy of coverage bytes for a glyph.</summary>
    public void StoreCoverage(IDrawingFontFace fontFace, uint glyphId, float fontSize, ReadOnlySpan<byte> coverage)
    {
        ArgumentNullException.ThrowIfNull(fontFace);
        ThrowIfDisposed();
        GlyphKey key = CreateKey(fontFace, glyphId, fontSize);
        byte[] copy = coverage.ToArray();
        if (TryGetEntry(key, out CacheEntry? entry))
        {
            entry.Coverage = copy;
            return;
        }
        Store(key, null, copy, hasOutline: false, mesh: null, hasMesh: false);
    }

    /// <summary>Copies cached coverage data into the caller's span when available.</summary>
    public bool TryGetCoverage(IDrawingFontFace fontFace, uint glyphId, float fontSize, Span<byte> destination, out int bytesWritten)
    {
        ArgumentNullException.ThrowIfNull(fontFace);
        ThrowIfDisposed();
        if (TryGetEntry(CreateKey(fontFace, glyphId, fontSize), out CacheEntry? entry) &&
            entry.Coverage is byte[] data && destination.Length >= data.Length)
        {
            data.CopyTo(destination);
            bytesWritten = data.Length;
            return true;
        }
        bytesWritten = 0;
        return false;
    }

    /// <summary>Removes all cached glyphs and resets cache telemetry.</summary>
    public void Clear()
    {
        ThrowIfDisposed();
        _entries.Clear();
        _lru.Clear();
        CacheHits = 0;
        CacheMisses = 0;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _entries.Clear();
        _lru.Clear();
        _disposed = true;
    }

    private bool TryGetEntry(GlyphKey key, out CacheEntry entry)
    {
        if (_entries.TryGetValue(key, out LinkedListNode<CacheEntry>? node))
        {
            _lru.Remove(node);
            _lru.AddFirst(node);
            CacheHits++;
            entry = node.Value;
            return true;
        }
        CacheMisses++;
        entry = null!;
        return false;
    }

    private void Store(GlyphKey key, DrawingPath? outline, byte[]? coverage, bool hasOutline, DrawingMesh2D? mesh, bool hasMesh)
    {
        if (_entries.TryGetValue(key, out LinkedListNode<CacheEntry>? existing))
        {
            if (hasOutline && !existing.Value.HasOutline)
            {
                existing.Value.Outline = outline;
                existing.Value.HasOutline = true;
            }
            existing.Value.Coverage ??= coverage;
            if (hasMesh && !existing.Value.HasMesh)
            {
                existing.Value.Mesh = mesh;
                existing.Value.HasMesh = true;
            }
            _lru.Remove(existing);
            _lru.AddFirst(existing);
            return;
        }
        CacheEntry entry = new(key, outline, coverage, hasOutline, mesh, hasMesh);
        LinkedListNode<CacheEntry> node = _lru.AddFirst(entry);
        _entries.Add(key, node);
        if (_entries.Count <= MaxEntries)
        {
            return;
        }

        LinkedListNode<CacheEntry> last = _lru.Last!;
        _lru.RemoveLast();
        _entries.Remove(last.Value.Key);
    }

    private static GlyphKey CreateKey(IDrawingFontFace face, uint glyphId, float fontSize)
    {
        if (!float.IsFinite(fontSize) || fontSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(fontSize));
        }

        int faceId = FaceIdentities.GetValue(face, static _ => new FaceIdentity(Interlocked.Increment(ref _nextFaceId))).Id;
        int quantized = Math.Max(1, checked((int)MathF.Round(fontSize * 64)));
        return new GlyphKey(faceId, glyphId, quantized);
    }

    private static float QuantizedSize(GlyphKey key) => key.QuantizedFontSize / 64f;

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
    private readonly record struct GlyphKey(int FaceId, uint GlyphId, int QuantizedFontSize);
    private sealed class CacheEntry(
        GlyphKey key,
        DrawingPath? outline,
        byte[]? coverage,
        bool hasOutline,
        DrawingMesh2D? mesh,
        bool hasMesh)
    {
        public GlyphKey Key { get; } = key;
        public DrawingPath? Outline { get; set; } = outline;
        public byte[]? Coverage { get; set; } = coverage;
        public bool HasOutline { get; set; } = hasOutline;
        public DrawingMesh2D? Mesh { get; set; } = mesh;
        public bool HasMesh { get; set; } = hasMesh;
    }
    private sealed record FaceIdentity(int Id);
}
