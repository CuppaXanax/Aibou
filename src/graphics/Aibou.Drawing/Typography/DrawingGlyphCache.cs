using System.Runtime.CompilerServices;

namespace Aibou.Drawing;

/// <summary>A bounded least-recently-used cache for scaled glyph outlines and raster data.</summary>
public sealed class DrawingGlyphCache : IDisposable
{
    private static readonly ConditionalWeakTable<IDrawingFontFace, FaceIdentity> FaceIdentities = new();
#pragma warning disable AIBOU012 // Shared identities must remain unique across caches.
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
    /// <summary>Gets the default outline and grayscale-coverage cache variant.</summary>
    public static DrawingGlyphCacheVariant DefaultVariant => DrawingGlyphCacheVariant.Default;
    /// <summary>Gets the number of successful cached lookups.</summary>
    public long CacheHits { get; private set; }
    /// <summary>Gets the number of uncached lookups.</summary>
    public long CacheMisses { get; private set; }
    /// <summary>Gets the number of currently cached glyph entries.</summary>
    public int Count => _entries.Count;

    /// <summary>Gets a cached outline, creating it at the cache's quantized font size on a cache miss.</summary>
    public DrawingPath? GetOrCreateOutline(IDrawingFontFace fontFace, uint glyphId, float fontSize, Func<float, DrawingPath?> create) =>
        GetOrCreateOutline(fontFace, glyphId, fontSize, DefaultVariant, create);

    /// <summary>Gets a cached outline for a specific raster and variation variant.</summary>
    public DrawingPath? GetOrCreateOutline(
        IDrawingFontFace fontFace,
        uint glyphId,
        float fontSize,
        DrawingGlyphCacheVariant variant,
        Func<float, DrawingPath?> create)
    {
        ArgumentNullException.ThrowIfNull(fontFace);
        ArgumentNullException.ThrowIfNull(create);
        ThrowIfDisposed();
        GlyphKey key = CreateKey(fontFace, glyphId, fontSize, variant);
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
    public DrawingMesh2D? GetOrCreateMesh(IDrawingFontFace fontFace, uint glyphId, float fontSize, Func<DrawingMesh2D?> create) =>
        GetOrCreateMesh(fontFace, glyphId, fontSize, DefaultVariant, create);

    /// <summary>Gets a cached tessellated fill mesh for a specific raster and variation variant.</summary>
    public DrawingMesh2D? GetOrCreateMesh(
        IDrawingFontFace fontFace,
        uint glyphId,
        float fontSize,
        DrawingGlyphCacheVariant variant,
        Func<DrawingMesh2D?> create)
    {
        ArgumentNullException.ThrowIfNull(fontFace);
        ArgumentNullException.ThrowIfNull(create);
        ThrowIfDisposed();
        GlyphKey key = CreateKey(fontFace, glyphId, fontSize, variant);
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
    public bool TryGetOutline(IDrawingFontFace fontFace, uint glyphId, float fontSize, out DrawingPath? outline) =>
        TryGetOutline(fontFace, glyphId, fontSize, DefaultVariant, out outline);

    /// <summary>Looks up an outline for a specific raster and variation variant.</summary>
    public bool TryGetOutline(
        IDrawingFontFace fontFace,
        uint glyphId,
        float fontSize,
        DrawingGlyphCacheVariant variant,
        out DrawingPath? outline)
    {
        ArgumentNullException.ThrowIfNull(fontFace);
        ThrowIfDisposed();
        if (TryGetEntry(CreateKey(fontFace, glyphId, fontSize, variant), out CacheEntry? entry) &&
            entry.HasOutline && entry.Outline is not null)
        {
            outline = entry.Outline;
            return true;
        }
        outline = null;
        return false;
    }

    /// <summary>Looks up a cached outline result, including a known-empty outline.</summary>
    /// <remarks>Returns true when the outline was evaluated and cached; <paramref name="outline"/> may be null.</remarks>
    public bool TryGetCachedOutline(
        IDrawingFontFace fontFace,
        uint glyphId,
        float fontSize,
        DrawingGlyphCacheVariant variant,
        out DrawingPath? outline)
    {
        ArgumentNullException.ThrowIfNull(fontFace);
        ThrowIfDisposed();
        if (TryGetEntry(CreateKey(fontFace, glyphId, fontSize, variant), out CacheEntry? entry) && entry.HasOutline)
        {
            outline = entry.Outline;
            return true;
        }

        outline = null;
        return false;
    }

    /// <summary>Stores an immutable copy of coverage bytes for a glyph.</summary>
    public void StoreCoverage(IDrawingFontFace fontFace, uint glyphId, float fontSize, ReadOnlySpan<byte> coverage) =>
        StoreCoverage(fontFace, glyphId, fontSize, DefaultVariant, coverage);

    /// <summary>Stores an immutable copy of grayscale coverage for a specific variant.</summary>
    public void StoreCoverage(
        IDrawingFontFace fontFace,
        uint glyphId,
        float fontSize,
        DrawingGlyphCacheVariant variant,
        ReadOnlySpan<byte> coverage)
    {
        ArgumentNullException.ThrowIfNull(fontFace);
        ThrowIfDisposed();
        if (variant.PixelFormat != DrawingPixelFormat.A8Unorm)
        {
            throw new ArgumentException("Grayscale coverage requires the A8 pixel format.", nameof(variant));
        }
        GlyphKey key = CreateKey(fontFace, glyphId, fontSize, variant);
        byte[] copy = coverage.ToArray();
        if (TryGetEntry(key, out CacheEntry? entry))
        {
            entry.Coverage = copy;
            return;
        }
        Store(key, null, copy, hasOutline: false, mesh: null, hasMesh: false);
    }

    /// <summary>Copies cached coverage data into the caller's span when available.</summary>
    public bool TryGetCoverage(IDrawingFontFace fontFace, uint glyphId, float fontSize, Span<byte> destination, out int bytesWritten) =>
        TryGetCoverage(fontFace, glyphId, fontSize, DefaultVariant, destination, out bytesWritten);

    /// <summary>Copies cached grayscale coverage into the caller's span without allocating.</summary>
    public bool TryGetCoverage(
        IDrawingFontFace fontFace,
        uint glyphId,
        float fontSize,
        DrawingGlyphCacheVariant variant,
        Span<byte> destination,
        out int bytesWritten)
    {
        ArgumentNullException.ThrowIfNull(fontFace);
        ThrowIfDisposed();
        if (TryGetEntry(CreateKey(fontFace, glyphId, fontSize, variant), out CacheEntry? entry) &&
            entry.Coverage is byte[] data && destination.Length >= data.Length)
        {
            data.CopyTo(destination);
            bytesWritten = data.Length;
            return true;
        }
        bytesWritten = 0;
        return false;
    }

    /// <summary>Stores an immutable copy of a glyph raster for a specific variant.</summary>
    public void StoreRaster(
        IDrawingFontFace fontFace,
        uint glyphId,
        float fontSize,
        DrawingGlyphCacheVariant variant,
        DrawingGlyphRaster raster)
    {
        ArgumentNullException.ThrowIfNull(fontFace);
        ThrowIfDisposed();
        if (variant.PixelFormat != raster.Info.PixelFormat || variant.AlphaMode != raster.Info.AlphaMode)
        {
            throw new ArgumentException("The raster metadata does not match the requested cache variant.", nameof(raster));
        }
        GlyphKey key = CreateKey(fontFace, glyphId, fontSize, variant);
        DrawingGlyphRaster copy = CopyRaster(raster);
        if (TryGetEntry(key, out CacheEntry? entry))
        {
            entry.Raster = copy;
            entry.HasRaster = true;
            return;
        }

        CacheEntry cacheEntry = new(key, null, null, hasOutline: false, null, hasMesh: false)
        {
            Raster = copy,
            HasRaster = true
        };
        StoreEntry(cacheEntry);
    }

    /// <summary>Gets a cached raster or rasterizes and retains it on a cache miss.</summary>
    /// <remarks>A cache hit does not call the font face and performs no allocation.</remarks>
    public bool TryGetOrRasterize(
        IDrawingRasterFontFace fontFace,
        uint glyphId,
        float fontSize,
        DrawingGlyphCacheVariant variant,
        out DrawingGlyphRaster raster)
    {
        ArgumentNullException.ThrowIfNull(fontFace);
        ThrowIfDisposed();
        GlyphKey key = CreateKey(fontFace, glyphId, fontSize, variant);
        if (TryGetEntry(key, out CacheEntry? entry) && entry.HasRaster)
        {
            raster = entry.Raster;
            return true;
        }

        if (!fontFace.TryRasterizeGlyph(glyphId, QuantizedSize(key), variant, out DrawingGlyphRaster created))
        {
            raster = default;
            return false;
        }
        if (created.Info.PixelFormat != variant.PixelFormat || created.Info.AlphaMode != variant.AlphaMode)
        {
            throw new InvalidDataException("The rasterizer returned pixels that do not match the requested format.");
        }

        DrawingGlyphRaster copy = CopyRaster(created);
        if (entry is not null)
        {
            entry.Raster = copy;
            entry.HasRaster = true;
        }
        else
        {
            CacheEntry newEntry = new(key, null, null, hasOutline: false, null, hasMesh: false)
            {
                Raster = copy,
                HasRaster = true
            };
            StoreEntry(newEntry);
        }
        raster = copy;
        return true;
    }

    /// <summary>Gets a cached raster without copying or allocating.</summary>
    public bool TryGetRaster(
        IDrawingFontFace fontFace,
        uint glyphId,
        float fontSize,
        DrawingGlyphCacheVariant variant,
        out DrawingGlyphRaster raster)
    {
        ArgumentNullException.ThrowIfNull(fontFace);
        ThrowIfDisposed();
        if (TryGetEntry(CreateKey(fontFace, glyphId, fontSize, variant), out CacheEntry? entry) && entry.HasRaster)
        {
            raster = entry.Raster;
            return true;
        }
        raster = default;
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
        StoreEntry(new CacheEntry(key, outline, coverage, hasOutline, mesh, hasMesh));
    }

    private void StoreEntry(CacheEntry entry)
    {
        LinkedListNode<CacheEntry> node = _lru.AddFirst(entry);
        _entries.Add(entry.Key, node);
        if (_entries.Count <= MaxEntries)
        {
            return;
        }

        LinkedListNode<CacheEntry> last = _lru.Last!;
        _lru.RemoveLast();
        _entries.Remove(last.Value.Key);
    }

    private static GlyphKey CreateKey(IDrawingFontFace face, uint glyphId, float fontSize, DrawingGlyphCacheVariant variant)
    {
        if (!float.IsFinite(fontSize) || fontSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(fontSize));
        }

        if (face is DrawingFontFallbackChain chain)
        {
            if (chain.TryResolveGlyph(glyphId, out IDrawingFontFace? childFace, out uint childGlyphId))
            {
                face = childFace;
                glyphId = childGlyphId;
            }
        }
        int faceId = FaceIdentities.GetValue(face, static _ => new FaceIdentity(Interlocked.Increment(ref _nextFaceId))).Id;
        int quantized = Math.Max(1, checked((int)MathF.Round(fontSize * 64)));
        return new GlyphKey(faceId, glyphId, quantized, variant);
    }

    private static float QuantizedSize(GlyphKey key) => key.QuantizedFontSize / 64f;

    private static DrawingGlyphRaster CopyRaster(DrawingGlyphRaster raster)
    {
        byte[] pixels = raster.Pixels.Span[..raster.Info.RequiredByteLength].ToArray();
        return new DrawingGlyphRaster(pixels, raster.Info);
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
    private readonly record struct GlyphKey(int FaceId, uint GlyphId, int QuantizedFontSize, DrawingGlyphCacheVariant Variant);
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
        public DrawingGlyphRaster Raster { get; set; }
        public bool HasRaster { get; set; }
    }
    private sealed record FaceIdentity(int Id);
}
