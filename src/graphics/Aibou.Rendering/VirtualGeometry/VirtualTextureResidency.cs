using System.Numerics;
using Aibou.Content.Assets;

namespace Aibou.Rendering.VirtualGeometry;

/// <summary>
/// Provides fixed-byte CPU residency for RGBA8 texture tiles, retaining a pinned coarsest-mip fallback while requested tiles stream in.
/// </summary>
public sealed class VirtualTextureResidency
{
    private readonly MipLevel[] _mips;
    private readonly int[] _tileToSlot;
    private readonly int[] _slotToTile;
    private readonly byte[][] _slots;
    private readonly ulong[] _lastUsedFrame;
    private readonly bool[] _requested;
    private readonly int[] _requestQueue;
    private readonly int _fallbackTileId;
    private int _queueHead;
    private int _queueCount;
    private ulong _frame;
    private int _faultsSinceUpdate;
    private bool _underPressure;

    /// <summary>Creates CPU virtual texture residency from an uncompressed RGBA8 texture.</summary>
    /// <param name="texture">Texture data used as the immutable backing store.</param>
    /// <param name="capacityBytes">Maximum cache bytes. The usable capacity is rounded down to whole tiles.</param>
    /// <param name="tileSize">Width and height of each square cache tile.</param>
    public VirtualTextureResidency(AibouTexture texture, int capacityBytes, int tileSize = 64)
    {
        ArgumentNullException.ThrowIfNull(texture);
        if (texture.Format is not (AibouTextureFormat.Rgba8Unorm or AibouTextureFormat.Rgba8Srgb))
        {
            throw new ArgumentException("Virtual texture residency requires uncompressed RGBA8 data.", nameof(texture));
        }

        if (texture.Width == 0 || texture.Height == 0 || texture.Width > int.MaxValue || texture.Height > int.MaxValue)
        {
            throw new ArgumentException("Texture dimensions must be positive and fit in a signed integer.", nameof(texture));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tileSize);

        int tileBytes = checked(checked(tileSize * tileSize) * 4);
        int slotCount = capacityBytes / tileBytes;
        if (capacityBytes < 0 || slotCount == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacityBytes), "Capacity must hold at least one complete tile.");
        }

        _mips = CreateMipChain(texture);
        TileSize = tileSize;
        TileByteSize = tileBytes;

        int totalTileCount = 0;
        for (int mip = 0; mip < _mips.Length; mip++)
        {
            MipLevel level = _mips[mip];
            level.TileColumns = DivideRoundUp(level.Width, tileSize);
            level.TileRows = DivideRoundUp(level.Height, tileSize);
            level.TileOffset = totalTileCount;
            totalTileCount = checked(totalTileCount + checked(level.TileColumns * level.TileRows));
        }

        _tileToSlot = new int[totalTileCount];
        Array.Fill(_tileToSlot, -1);
        int effectiveSlotCount = Math.Min(slotCount, totalTileCount);
        _slotToTile = new int[effectiveSlotCount];
        Array.Fill(_slotToTile, -1);
        _slots = new byte[effectiveSlotCount][];
        _lastUsedFrame = new ulong[effectiveSlotCount];
        for (int slot = 0; slot < effectiveSlotCount; slot++)
        {
            _slots[slot] = new byte[tileBytes];
        }

        _requested = new bool[totalTileCount];
        _requestQueue = new int[totalTileCount];

        int fallbackMip = _mips.Length - 1;
        _fallbackTileId = _mips[fallbackMip].TileOffset;
        PinnedFallbackMipLevel = fallbackMip;
        LoadTileIntoSlot(_fallbackTileId, slot: 0);
        _lastUsedFrame[0] = ulong.MaxValue;
        ResidentTileCount = 1;
        ResidentBytes = TileByteSize;
        _frame = 1;
    }

    /// <summary>Gets the tile edge in texels.</summary>
    public int TileSize { get; }

    /// <summary>Gets the fixed byte size of each resident tile, including padding at texture edges.</summary>
    public int TileByteSize { get; }

    /// <summary>Gets the cache capacity in whole tiles.</summary>
    public int CapacityBytes => _slots.Length * TileByteSize;

    /// <summary>Gets the bytes currently occupied by resident tiles.</summary>
    public int ResidentBytes { get; private set; }

    /// <summary>Gets the number of resident tiles, including the pinned fallback tile.</summary>
    public int ResidentTileCount { get; private set; }

    /// <summary>Gets the number of mip levels, including the base mip.</summary>
    public int MipCount => _mips.Length;

    /// <summary>Gets the coarsest mip level, whose single tile is permanently resident.</summary>
    public int PinnedFallbackMipLevel { get; }

    /// <summary>Gets the number of distinct tile requests awaiting service.</summary>
    public int PendingTileCount => _queueCount;

    /// <summary>Gets the number of distinct missing-tile requests recorded since the last update.</summary>
    public int PageFaultsLastUpdate { get; private set; }

    /// <summary>Gets the total number of distinct demand misses.</summary>
    public long TotalDemandMisses { get; private set; }

    /// <summary>Gets the total number of tiles loaded into the cache.</summary>
    public long TotalTilesLoaded { get; private set; }

    /// <summary>Gets the total number of non-pinned tiles evicted from the cache.</summary>
    public long TotalTilesEvicted { get; private set; }

    /// <summary>Gets whether requests remain pending after the most recent update.</summary>
    public bool IsUnderPressure => _underPressure;

    /// <summary>Gets the number of transitions into a frame with unserviced requests.</summary>
    public long TotalPressureEvents { get; private set; }

    /// <summary>Gets the number of transitions from pending demand back to a fully serviced queue.</summary>
    public long TotalRecoveryEvents { get; private set; }

    /// <summary>Gets the fraction of cache capacity occupied by resident tiles.</summary>
    public float ResidentPressure => ResidentBytes / (float)CapacityBytes;

    /// <summary>Gets the width of a mip in texels.</summary>
    public int GetMipWidth(int mipLevel) => GetMip(mipLevel).Width;

    /// <summary>Gets the height of a mip in texels.</summary>
    public int GetMipHeight(int mipLevel) => GetMip(mipLevel).Height;

    /// <summary>Gets the number of tiles across a mip level.</summary>
    public int GetTileColumns(int mipLevel) => GetMip(mipLevel).TileColumns;

    /// <summary>Gets the number of tiles down a mip level.</summary>
    public int GetTileRows(int mipLevel) => GetMip(mipLevel).TileRows;

    /// <summary>Returns whether the given tile is resident.</summary>
    public bool IsResident(int mipLevel, int tileX, int tileY)
        => _tileToSlot[GetTileId(mipLevel, tileX, tileY)] >= 0;

    /// <summary>Requests a tile for a later <see cref="UpdateStreaming"/> call. Returns false if it is already resident or queued.</summary>
    public bool RequestTile(int mipLevel, int tileX, int tileY)
    {
        int tileId = GetTileId(mipLevel, tileX, tileY);
        if (_tileToSlot[tileId] >= 0 || _requested[tileId])
        {
            return false;
        }

        _requested[tileId] = true;
        int tail = (_queueHead + _queueCount) % _requestQueue.Length;
        _requestQueue[tail] = tileId;
        _queueCount++;
        _faultsSinceUpdate++;
        TotalDemandMisses++;
        return true;
    }

    /// <summary>
    /// Samples one UV per cluster into tightly packed RGBA8 output, requesting missing tiles at
    /// <paramref name="desiredMipLevel"/> and sampling the nearest resident coarser tile meanwhile.
    /// UVs repeat-wrap and texels are sampled at their centers using nearest-neighbor filtering.
    /// </summary>
    public void SampleClusterUvsToRgba8(ReadOnlySpan<Vector2> clusterUvs, Span<byte> packedRgba8, int desiredMipLevel = 0)
    {
        _ = GetMip(desiredMipLevel);
        int requiredBytes = checked(clusterUvs.Length * 4);
        if (packedRgba8.Length < requiredBytes)
        {
            throw new ArgumentException("Destination must contain four bytes per cluster UV.", nameof(packedRgba8));
        }

        for (int i = 0; i < clusterUvs.Length; i++)
        {
            Vector2 uv = clusterUvs[i];
            if (!float.IsFinite(uv.X) || !float.IsFinite(uv.Y))
            {
                throw new ArgumentOutOfRangeException(nameof(clusterUvs), "Texture coordinates must be finite.");
            }

            int requestedMip = desiredMipLevel;
            MipLevel requestedLevel = _mips[requestedMip];
            float wrappedU = uv.X - MathF.Floor(uv.X);
            float wrappedV = uv.Y - MathF.Floor(uv.Y);
            int texelX = Math.Min((int)(wrappedU * requestedLevel.Width), requestedLevel.Width - 1);
            int texelY = Math.Min((int)(wrappedV * requestedLevel.Height), requestedLevel.Height - 1);
            int tileId = GetTileIdForTexel(requestedMip, texelX, texelY);
            RequestTile(requestedMip, texelX / TileSize, texelY / TileSize);

            int residentTileId = tileId;
            int residentMip = requestedMip;
            while (_tileToSlot[residentTileId] < 0 && residentMip < PinnedFallbackMipLevel)
            {
                residentMip++;
                MipLevel fallbackLevel = _mips[residentMip];
                int coarseX = Math.Min((int)(wrappedU * fallbackLevel.Width), fallbackLevel.Width - 1);
                int coarseY = Math.Min((int)(wrappedV * fallbackLevel.Height), fallbackLevel.Height - 1);
                residentTileId = GetTileIdForTexel(residentMip, coarseX, coarseY);
            }

            int slot = _tileToSlot[residentTileId];
            _lastUsedFrame[slot] = _frame;
            MipLevel residentLevel = _mips[residentMip];
            int residentX = Math.Min((int)(wrappedU * residentLevel.Width), residentLevel.Width - 1);
            int residentY = Math.Min((int)(wrappedV * residentLevel.Height), residentLevel.Height - 1);
            int tileX = residentX % TileSize;
            int tileY = residentY % TileSize;
            int sourceOffset = (tileY * TileSize + tileX) * 4;
            _slots[slot].AsSpan(sourceOffset, 4).CopyTo(packedRgba8.Slice(i * 4, 4));
        }
    }

    /// <summary>
    /// Loads up to <paramref name="maxTilesToLoad"/> queued tiles, evicting least-recently-used
    /// non-pinned tiles as needed. Requests that cannot be serviced remain queued for recovery.
    /// </summary>
    /// <returns>The number of tiles loaded.</returns>
    public int UpdateStreaming(int maxTilesToLoad = 8)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxTilesToLoad);

        PageFaultsLastUpdate = _faultsSinceUpdate;
        _faultsSinceUpdate = 0;
        int loadCount = 0;
        int requestsToVisit = _queueCount;
        for (int i = 0; i < requestsToVisit && loadCount < maxTilesToLoad; i++)
        {
            int tileId = DequeueRequest();
            if (_tileToSlot[tileId] >= 0)
            {
                _requested[tileId] = false;
                continue;
            }

            int slot = FindFreeSlot();
            bool hadFreeSlot = slot >= 0;
            if (slot < 0)
            {
                slot = FindEvictionVictim();
                if (slot < 0)
                {
                    EnqueueExistingRequest(tileId);
                    for (int remaining = i + 1; remaining < requestsToVisit; remaining++)
                    {
                        EnqueueExistingRequest(DequeueRequest());
                    }

                    break;
                }

                int evictedTileId = _slotToTile[slot];
                _tileToSlot[evictedTileId] = -1;
                _slotToTile[slot] = -1;
                _requested[evictedTileId] = false;
                TotalTilesEvicted++;
            }

            _requested[tileId] = false;
            LoadTileIntoSlot(tileId, slot);
            _lastUsedFrame[slot] = _frame;
            if (hadFreeSlot)
            {
                ResidentTileCount++;
                ResidentBytes += TileByteSize;
            }

            TotalTilesLoaded++;
            loadCount++;
        }

        bool pressure = _queueCount > 0;
        if (pressure && !_underPressure)
        {
            TotalPressureEvents++;
        }
        else if (!pressure && _underPressure)
        {
            TotalRecoveryEvents++;
        }

        _underPressure = pressure;
        _frame++;
        return loadCount;
    }

    private MipLevel GetMip(int mipLevel)
    {
        if ((uint)mipLevel >= (uint)_mips.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(mipLevel));
        }

        return _mips[mipLevel];
    }

    private int GetTileId(int mipLevel, int tileX, int tileY)
    {
        MipLevel mip = GetMip(mipLevel);
        if ((uint)tileX >= (uint)mip.TileColumns)
        {
            throw new ArgumentOutOfRangeException(nameof(tileX));
        }

        if ((uint)tileY >= (uint)mip.TileRows)
        {
            throw new ArgumentOutOfRangeException(nameof(tileY));
        }

        return mip.TileOffset + tileY * mip.TileColumns + tileX;
    }

    private int GetTileIdForTexel(int mipLevel, int x, int y)
    {
        MipLevel mip = _mips[mipLevel];
        return mip.TileOffset + (y / TileSize) * mip.TileColumns + x / TileSize;
    }

    private int FindFreeSlot()
    {
        for (int slot = 0; slot < _slotToTile.Length; slot++)
        {
            if (_slotToTile[slot] < 0)
            {
                return slot;
            }
        }

        return -1;
    }

    private int FindEvictionVictim()
    {
        int victim = -1;
        ulong oldestUse = ulong.MaxValue;
        for (int slot = 0; slot < _slotToTile.Length; slot++)
        {
            int tileId = _slotToTile[slot];
            if (tileId < 0 || tileId == _fallbackTileId || _lastUsedFrame[slot] == _frame)
            {
                continue;
            }

            if (_lastUsedFrame[slot] < oldestUse)
            {
                oldestUse = _lastUsedFrame[slot];
                victim = slot;
            }
        }

        return victim;
    }

    private int DequeueRequest()
    {
        int tileId = _requestQueue[_queueHead];
        _queueHead = (_queueHead + 1) % _requestQueue.Length;
        _queueCount--;
        return tileId;
    }

    private void EnqueueExistingRequest(int tileId)
    {
        int tail = (_queueHead + _queueCount) % _requestQueue.Length;
        _requestQueue[tail] = tileId;
        _queueCount++;
    }

    private void LoadTileIntoSlot(int tileId, int slot)
    {
        int mipIndex = 0;
        while (mipIndex + 1 < _mips.Length && tileId >= _mips[mipIndex + 1].TileOffset)
        {
            mipIndex++;
        }

        MipLevel mip = _mips[mipIndex];
        int localTileId = tileId - mip.TileOffset;
        int tileX = localTileId % mip.TileColumns;
        int tileY = localTileId / mip.TileColumns;
        int sourceX = tileX * TileSize;
        int sourceY = tileY * TileSize;
        int copyWidth = Math.Min(TileSize, mip.Width - sourceX);
        int copyHeight = Math.Min(TileSize, mip.Height - sourceY);
        byte[] destination = _slots[slot];
        Array.Clear(destination);
        for (int row = 0; row < copyHeight; row++)
        {
            int sourceOffset = ((sourceY + row) * mip.Width + sourceX) * 4;
            int destinationOffset = row * TileSize * 4;
            mip.Pixels.AsSpan(sourceOffset, copyWidth * 4).CopyTo(destination.AsSpan(destinationOffset));
        }

        _slotToTile[slot] = tileId;
        _tileToSlot[tileId] = slot;
    }

    private static MipLevel[] CreateMipChain(AibouTexture texture)
    {
        int width = (int)texture.Width;
        int height = (int)texture.Height;
        var levels = new List<MipLevel>();
        if (texture.MipLevels.Length > 0)
        {
            for (int i = 0; i < texture.MipLevels.Length; i++)
            {
                AibouTextureMip source = texture.MipLevels[i];
                if (source.Width != (uint)width || source.Height != (uint)height)
                {
                    throw new ArgumentException($"Mip {i} dimensions do not match the expected RGBA8 mip dimensions.", nameof(texture));
                }

                int byteCount = checked(checked(width * height) * 4);
                if (source.Data.Length != byteCount)
                {
                    throw new ArgumentException($"Mip {i} must contain exactly four bytes per texel.", nameof(texture));
                }

                levels.Add(new MipLevel(width, height, (byte[])source.Data.Clone()));
                if (width == 1 && height == 1 && i != texture.MipLevels.Length - 1)
                {
                    throw new ArgumentException("Mip chain contains levels after its 1x1 mip.", nameof(texture));
                }

                width = Math.Max(1, width / 2);
                height = Math.Max(1, height / 2);
            }
        }
        else
        {
            int byteCount = checked(checked(width * height) * 4);
            if (texture.RgbaPixels.Length != byteCount)
            {
                throw new ArgumentException("Base level must contain exactly four bytes per texel.", nameof(texture));
            }

            levels.Add(new MipLevel(width, height, (byte[])texture.RgbaPixels.Clone()));
        }

        while (levels[^1].Width > 1 || levels[^1].Height > 1)
        {
            MipLevel previous = levels[^1];
            int nextWidth = Math.Max(1, previous.Width / 2);
            int nextHeight = Math.Max(1, previous.Height / 2);
            levels.Add(new MipLevel(nextWidth, nextHeight, Downsample(previous, nextWidth, nextHeight)));
        }

        return levels.ToArray();
    }

    private static byte[] Downsample(MipLevel source, int width, int height)
    {
        var pixels = new byte[checked(checked(width * height) * 4)];
        for (int y = 0; y < height; y++)
        {
            int sourceTop = y * source.Height / height;
            int sourceBottom = (y + 1) * source.Height / height;
            for (int x = 0; x < width; x++)
            {
                int sourceLeft = x * source.Width / width;
                int sourceRight = (x + 1) * source.Width / width;
                int sampleCount = (sourceRight - sourceLeft) * (sourceBottom - sourceTop);
                for (int channel = 0; channel < 4; channel++)
                {
                    int sum = 0;
                    for (int sourceY = sourceTop; sourceY < sourceBottom; sourceY++)
                    {
                        for (int sourceX = sourceLeft; sourceX < sourceRight; sourceX++)
                        {
                            int sourceIndex = (sourceY * source.Width + sourceX) * 4 + channel;
                            sum += source.Pixels[sourceIndex];
                        }
                    }

                    pixels[(y * width + x) * 4 + channel] = (byte)((sum + sampleCount / 2) / sampleCount);
                }
            }
        }

        return pixels;
    }

    private static int DivideRoundUp(int value, int divisor) => (value + divisor - 1) / divisor;

    private sealed class MipLevel(int width, int height, byte[] pixels)
    {
        public int Width { get; } = width;
        public int Height { get; } = height;
        public byte[] Pixels { get; } = pixels;
        public int TileColumns { get; set; }
        public int TileRows { get; set; }
        public int TileOffset { get; set; }
    }
}
