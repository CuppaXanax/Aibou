using System.Buffers;
using System.Runtime.CompilerServices;
using Aibou.RHI;

namespace Aibou.Drawing.Gpu;

/// <summary>Device-owned, bounded GPU glyph atlases and their LRU metadata.</summary>
internal sealed class GpuGlyphAtlas : IDisposable
{
    internal const int Width = 1024;
    internal const int Height = 1024;
    internal const int MaximumEntries = 4096;
    private const int MaximumRasterFailures = 1024;
    private const int Padding = 1;
    private readonly IRHIDevice _device;
    private readonly Dictionary<GlyphKey, LinkedListNode<Entry>> _entries = [];
    private readonly LinkedList<Entry> _lru = [];
    private readonly Dictionary<GlyphKey, byte> _rasterFailures = [];
    private readonly Queue<GlyphKey> _rasterFailureOrder = [];
    private readonly AtlasPage?[] _pages = new AtlasPage[Enum.GetValues<GpuGlyphAtlasKind>().Length];
    private bool _disposed;

    internal GpuGlyphAtlas(IRHIDevice device) => _device = device;

    internal int Count => _entries.Count;
    internal long UploadCount { get; private set; }

    internal bool TryGet(
        IDrawingFontFace face,
        uint glyphId,
        DrawingFontVariations variations,
        GpuGlyphAtlasKind kind,
        int sizeBucket,
        DrawingFontHintingMode hinting,
        out Entry entry,
        int generatorVersion = 0)
    {
        ThrowIfDisposed();
        GlyphKey key = CreateKey(face, glyphId, variations, kind, sizeBucket, hinting, generatorVersion);
        if (_entries.TryGetValue(key, out LinkedListNode<Entry>? node))
        {
            if (!ReferenceEquals(node, _lru.First))
            {
                _lru.Remove(node);
                _lru.AddFirst(node);
            }
            entry = node.Value;
            return true;
        }

        entry = null!;
        return false;
    }

    internal bool HasRasterFailure(
        IDrawingFontFace face,
        uint glyphId,
        DrawingFontVariations variations,
        GpuGlyphAtlasKind kind,
        int sizeBucket,
        DrawingFontHintingMode hinting,
        int generatorVersion = 0)
    {
        ThrowIfDisposed();
        return _rasterFailures.ContainsKey(CreateKey(face, glyphId, variations, kind, sizeBucket, hinting, generatorVersion));
    }

    internal void RememberRasterFailure(
        IDrawingFontFace face,
        uint glyphId,
        DrawingFontVariations variations,
        GpuGlyphAtlasKind kind,
        int sizeBucket,
        DrawingFontHintingMode hinting,
        int generatorVersion = 0)
    {
        GlyphKey key = CreateKey(face, glyphId, variations, kind, sizeBucket, hinting, generatorVersion);
        if (_rasterFailures.ContainsKey(key))
        {
            return;
        }

        if (_rasterFailureOrder.Count == MaximumRasterFailures)
        {
            _rasterFailures.Remove(_rasterFailureOrder.Dequeue());
        }

        _rasterFailures.Add(key, 0);
        _rasterFailureOrder.Enqueue(key);
    }

    internal bool TryStore(
        IDrawingFontFace face,
        uint glyphId,
        DrawingFontVariations variations,
        GpuGlyphAtlasKind kind,
        int sizeBucket,
        DrawingFontHintingMode hinting,
        DrawingGlyphRaster raster,
        out Entry entry,
        int generatorVersion = 0)
    {
        ThrowIfDisposed();
        GlyphKey key = CreateKey(face, glyphId, variations, kind, sizeBucket, hinting, generatorVersion);
        if (_entries.TryGetValue(key, out LinkedListNode<Entry>? existing))
        {
            _lru.Remove(existing);
            _lru.AddFirst(existing);
            entry = existing.Value;
            return true;
        }
        _rasterFailures.Remove(key);

        DrawingGlyphRasterInfo info = raster.Info;
        if (!IsValidRaster(kind, raster))
        {
            entry = null!;
            return false;
        }

        bool waitedForIdle = false;
        while (_entries.Count >= MaximumEntries)
        {
            if (!TryEvictOne(null, ref waitedForIdle))
            {
                entry = null!;
                return false;
            }
        }

        AtlasPage page = GetPage(kind);
        AtlasRect packed;
        if (!TryAllocate(page, info.Width + Padding * 2, info.Height + Padding * 2, out packed))
        {
            while (TryEvictOne(page, ref waitedForIdle))
            {
                if (TryAllocate(page, info.Width + Padding * 2, info.Height + Padding * 2, out packed))
                {
                    goto allocated;
                }
            }

            entry = null!;
            return false;
        }

    allocated:
        try
        {
            Upload(page, kind, packed, raster);
        }
        catch
        {
            page.Free(packed);
            throw;
        }

        Entry created = new(key, page, packed, info, kind);
        LinkedListNode<Entry> node = _lru.AddFirst(created);
        _entries.Add(key, node);

        entry = created;
        return true;
    }

    internal static void ReleasePins(Entry[] pins, int count)
    {
        for (int i = 0; i < count; i++)
        {
            pins[i].PinCount--;
        }

        ArrayPool<Entry>.Shared.Return(pins, clearArray: true);
    }

    internal static Entry[] RentPinBuffer(int minimumLength) => ArrayPool<Entry>.Shared.Rent(minimumLength);

    internal static Entry[] GrowPinBuffer(Entry[] pins, int count, int minimumLength)
    {
        Entry[] resized = RentPinBuffer(minimumLength);
        pins.AsSpan(0, count).CopyTo(resized);
        ArrayPool<Entry>.Shared.Return(pins, clearArray: true);
        return resized;
    }

    internal static bool IsValidRaster(GpuGlyphAtlasKind kind, DrawingGlyphRaster raster)
    {
        DrawingGlyphRasterInfo info = raster.Info;
        int bytesPerPixel = kind == GpuGlyphAtlasKind.Coverage ? 1 : 4;
        return info.Width > 0 && info.Height > 0 &&
            info.Width <= Width - Padding * 2 && info.Height <= Height - Padding * 2 &&
            info.PixelFormat == (kind == GpuGlyphAtlasKind.Coverage
                ? DrawingPixelFormat.A8Unorm : DrawingPixelFormat.Rgba8Unorm) &&
            info.RowStrideBytes >= checked(info.Width * bytesPerPixel) &&
            raster.Pixels.Length >= RequiredByteLength(info, bytesPerPixel);
    }

    private AtlasPage GetPage(GpuGlyphAtlasKind kind)
    {
        int index = (int)kind;
        return _pages[index] ??= new AtlasPage(_device, kind);
    }

    private bool TryEvictOne(AtlasPage? requiredPage, ref bool waitedForIdle)
    {
        for (LinkedListNode<Entry>? node = _lru.Last; node is not null; node = node.Previous)
        {
            Entry candidate = node.Value;
            if (candidate.PinCount != 0 || requiredPage is not null && !ReferenceEquals(candidate.Page, requiredPage))
            {
                continue;
            }

            if (!waitedForIdle)
            {
                // Wait once before freeing any texels referenced by submitted draws in this store attempt.
                _device.WaitIdle();
                waitedForIdle = true;
            }
            candidate.Page.Free(candidate.PackedRect);
            _entries.Remove(candidate.Key);
            _lru.Remove(node);
            return true;
        }

        return false;
    }

    private static bool TryAllocate(AtlasPage page, int width, int height, out AtlasRect rect) =>
        page.TryAllocate(width, height, out rect);

    private void Upload(AtlasPage page, GpuGlyphAtlasKind kind, AtlasRect packed, DrawingGlyphRaster raster)
    {
        DrawingGlyphRasterInfo info = raster.Info;
        ReadOnlySpan<byte> pixels = raster.Pixels.Span;
        int bytesPerPixel = kind == GpuGlyphAtlasKind.Coverage ? 1 : 4;
        int rowBytes = checked((info.Width + Padding * 2) * bytesPerPixel);
        int byteLength = checked(rowBytes * (info.Height + Padding * 2));
        byte[] rented = ArrayPool<byte>.Shared.Rent(byteLength);
        try
        {
            Span<byte> destination = rented.AsSpan(0, byteLength);
            destination.Clear();
            for (int y = 0; y < info.Height; y++)
            {
                ReadOnlySpan<byte> sourceRow = pixels.Slice(y * info.RowStrideBytes, info.Width * bytesPerPixel);
                Span<byte> destinationRow = destination.Slice((y + Padding) * rowBytes + Padding * bytesPerPixel,
                    info.Width * bytesPerPixel);
                if (kind == GpuGlyphAtlasKind.Color && info.AlphaMode == DrawingAlphaMode.Straight)
                {
                    for (int x = 0; x < info.Width; x++)
                    {
                        int offset = x * 4;
                        byte alpha = sourceRow[offset + 3];
                        destinationRow[offset] = (byte)((sourceRow[offset] * alpha + 127) / 255);
                        destinationRow[offset + 1] = (byte)((sourceRow[offset + 1] * alpha + 127) / 255);
                        destinationRow[offset + 2] = (byte)((sourceRow[offset + 2] * alpha + 127) / 255);
                        destinationRow[offset + 3] = alpha;
                    }
                }
                else
                {
                    sourceRow.CopyTo(destinationRow);
                }
            }

            _device.UploadTextureRegion2D(page.Texture, destination, (uint)packed.X, (uint)packed.Y,
                (uint)(info.Width + Padding * 2), (uint)(info.Height + Padding * 2), (uint)rowBytes);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }

        UploadCount++;
    }

    private static GlyphKey CreateKey(
        IDrawingFontFace face,
        uint glyphId,
        DrawingFontVariations variations,
        GpuGlyphAtlasKind kind,
        int sizeBucket,
        DrawingFontHintingMode hinting,
        int generatorVersion = 0)
    {
        return new GlyphKey(face, glyphId, variations, kind,
            kind == GpuGlyphAtlasKind.Msdf ? 0 : sizeBucket, hinting,
            kind == GpuGlyphAtlasKind.Msdf ? generatorVersion : 0);
    }

    private static int RequiredByteLength(DrawingGlyphRasterInfo info, int bytesPerPixel) =>
        info.Height == 0 ? 0 : checked((info.Height - 1) * info.RowStrideBytes + info.Width * bytesPerPixel);

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _entries.Clear();
        _lru.Clear();
        _rasterFailures.Clear();
        _rasterFailureOrder.Clear();
        foreach (AtlasPage? page in _pages)
        {
            page?.Dispose();
        }
    }

    internal sealed class Entry
    {
        internal readonly GlyphKey Key;
        internal readonly AtlasPage Page;
        internal readonly AtlasRect PackedRect;
        private readonly DrawingGlyphRasterInfo _rasterInfo;
        internal readonly GpuGlyphAtlasKind Kind;

        internal Entry(GlyphKey key, AtlasPage page, AtlasRect packedRect, DrawingGlyphRasterInfo rasterInfo, GpuGlyphAtlasKind kind)
        {
            Key = key;
            Page = page;
            PackedRect = packedRect;
            _rasterInfo = rasterInfo;
            Kind = kind;
        }

        internal int X => PackedRect.X + Padding;
        internal int Y => PackedRect.Y + Padding;
        internal int Width => _rasterInfo.Width;
        internal int Height => _rasterInfo.Height;
        internal DrawingGlyphRasterInfo RasterInfo => _rasterInfo;
        internal RHITextureHandle Texture => Page.Texture;
        internal int PinCount { get; set; }
    }

    internal readonly struct GlyphKey(
        IDrawingFontFace face,
        uint glyphId,
        DrawingFontVariations variations,
        GpuGlyphAtlasKind kind,
        int sizeBucket,
        DrawingFontHintingMode hinting,
        int generatorVersion) : IEquatable<GlyphKey>
    {
        private readonly IDrawingFontFace _face = face;
        private readonly uint _glyphId = glyphId;
        private readonly DrawingFontVariations _variations = variations;
        private readonly GpuGlyphAtlasKind _kind = kind;
        private readonly int _sizeBucket = sizeBucket;
        private readonly DrawingFontHintingMode _hinting = hinting;
        private readonly int _generatorVersion = generatorVersion;

        public bool Equals(GlyphKey other) =>
            ReferenceEquals(_face, other._face) && _glyphId == other._glyphId &&
            _kind == other._kind && _sizeBucket == other._sizeBucket &&
            _hinting == other._hinting && _generatorVersion == other._generatorVersion &&
            _variations.Equals(other._variations);

        public override bool Equals(object? obj) => obj is GlyphKey other && Equals(other);
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = RuntimeHelpers.GetHashCode(_face);
                hash = (hash * 397) ^ (int)_glyphId;
                hash = (hash * 397) ^ _variations.GetHashCode();
                hash = (hash * 397) ^ (int)_kind;
                hash = (hash * 397) ^ _sizeBucket;
                hash = (hash * 397) ^ (int)_hinting;
                return (hash * 397) ^ _generatorVersion;
            }
        }
    }

    internal readonly record struct AtlasRect(int X, int Y, int Width, int Height);

    internal sealed class AtlasPage : IDisposable
    {
        private readonly IRHIDevice _device;
        private readonly List<AtlasRect> _freeRects = [new AtlasRect(0, 0, Width, Height)];
        private bool _disposed;

        internal AtlasPage(IRHIDevice device, GpuGlyphAtlasKind kind)
        {
            _device = device;
            DrawingPixelFormat format = kind == GpuGlyphAtlasKind.Coverage
                ? DrawingPixelFormat.A8Unorm
                : DrawingPixelFormat.Rgba8Unorm;
            Texture = device.CreateTexture(new RHITextureDesc(
                Width, Height, GpuDrawingDevice.ToRHIFormat(format),
                RHITextureUsage.ShaderResource | RHITextureUsage.CopyDst,
                DebugName: $"DrawingGlyphAtlas{kind}"));
        }

        internal RHITextureHandle Texture { get; }
        internal bool TryAllocate(int width, int height, out AtlasRect rect)
        {
            int bestIndex = -1;
            int bestWaste = int.MaxValue;
            for (int i = 0; i < _freeRects.Count; i++)
            {
                AtlasRect free = _freeRects[i];
                if (width > free.Width || height > free.Height)
                {
                    continue;
                }

                int waste = free.Width * free.Height - width * height;
                if (waste < bestWaste)
                {
                    bestIndex = i;
                    bestWaste = waste;
                }
            }

            if (bestIndex < 0)
            {
                rect = default;
                return false;
            }

            AtlasRect selected = _freeRects[bestIndex];
            _freeRects.RemoveAt(bestIndex);
            rect = new AtlasRect(selected.X, selected.Y, width, height);
            int remainingWidth = selected.Width - width;
            int remainingHeight = selected.Height - height;
            if (remainingWidth > 0)
            {
                _freeRects.Add(new AtlasRect(selected.X + width, selected.Y, remainingWidth, height));
            }
            if (remainingHeight > 0)
            {
                _freeRects.Add(new AtlasRect(selected.X, selected.Y + height, selected.Width, remainingHeight));
            }
            return true;
        }

        internal void Free(AtlasRect rect)
        {
            _freeRects.Add(rect);
            bool merged;
            do
            {
                merged = false;
                for (int i = 0; i < _freeRects.Count && !merged; i++)
                {
                    for (int j = i + 1; j < _freeRects.Count; j++)
                    {
                        AtlasRect a = _freeRects[i];
                        AtlasRect b = _freeRects[j];
                        if (a.Y == b.Y && a.Height == b.Height && (a.X + a.Width == b.X || b.X + b.Width == a.X))
                        {
                            _freeRects[i] = new AtlasRect(Math.Min(a.X, b.X), a.Y, a.Width + b.Width, a.Height);
                        }
                        else if (a.X == b.X && a.Width == b.Width && (a.Y + a.Height == b.Y || b.Y + b.Height == a.Y))
                        {
                            _freeRects[i] = new AtlasRect(a.X, Math.Min(a.Y, b.Y), a.Width, a.Height + b.Height);
                        }
                        else
                        {
                            continue;
                        }

                        _freeRects.RemoveAt(j);
                        merged = true;
                        break;
                    }
                }
            }
            while (merged);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _device.DestroyTexture(Texture);
            _freeRects.Clear();
        }
    }
}
