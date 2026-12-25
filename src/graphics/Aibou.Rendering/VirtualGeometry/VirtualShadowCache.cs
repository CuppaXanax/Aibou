using System.Numerics;
using Aibou.Content.VirtualGeometry;

namespace Aibou.Rendering.VirtualGeometry;

/// <summary>
/// Provides bounded demand-paged directional shadow depth for a static virtual-geometry mesh.
/// Missing fine tiles use a coarsest-LOD fallback until the tile is serviced by <see cref="Update"/>.
/// </summary>
public sealed class VirtualShadowCache
{
    private readonly VirtualGeometryMesh _mesh;
    private readonly int _tileGridSize;
    private readonly int _maxResidentTiles;
    private readonly int _maxPendingRequests;
    private readonly float[][] _tileDepth;
    private readonly VirtualShadowTileKey[] _residentKeys;
    private readonly bool[] _resident;
    private readonly long[] _lastUsed;
    private readonly VirtualShadowTileKey[] _requests;
    private readonly float[] _coarseDepth;
    private readonly Vector3[] _projectedVertices;
    private Matrix4x4 _worldToShadow;
    private int _finestLod;
    private int _requestCount;
    private long _clock;

    /// <summary>Gets the virtual shadow-map resolution in texels per side.</summary>
    public int VirtualResolution { get; }
    /// <summary>Gets the resident tile resolution in texels per side.</summary>
    public int TileResolution { get; }
    /// <summary>Gets the coarse fallback resolution in texels per side.</summary>
    public int CoarseResolution { get; }
    /// <summary>Gets the maximum number of fine tiles retained in memory.</summary>
    public int MaxResidentTiles => _maxResidentTiles;
    /// <summary>Gets the maximum number of pending demand requests retained.</summary>
    public int MaxPendingRequests => _maxPendingRequests;
    /// <summary>Gets or sets the maximum number of tiles rasterized by each update.</summary>
    public int MaxLoadsPerUpdate { get; set; } = 4;
    /// <summary>Gets the number of resident fine tiles.</summary>
    public int ResidentTileCount { get; private set; }
    /// <summary>Gets the number of pending tile requests.</summary>
    public int PendingRequestCount => _requestCount;
    /// <summary>Gets the total number of fine tiles rasterized.</summary>
    public long TotalTilesLoaded { get; private set; }
    /// <summary>Gets the total number of fine tiles evicted.</summary>
    public long TotalTilesEvicted { get; private set; }

    /// <summary>Initializes a bounded directional shadow cache for static mesh geometry.</summary>
    /// <param name="mesh">Static virtual geometry used to rasterize depth.</param>
    /// <param name="worldToShadow">Transforms world coordinates into normalized shadow coordinates (x/y in [0,1], depth in [0,1]).</param>
    /// <param name="virtualResolution">Virtual map width and height in texels.</param>
    /// <param name="tileResolution">Resident tile width and height in texels.</param>
    /// <param name="maxResidentTiles">Maximum fine tiles retained at once.</param>
    /// <param name="coarseResolution">Fallback map width and height in texels.</param>
    public VirtualShadowCache(
        VirtualGeometryMesh mesh,
        Matrix4x4 worldToShadow,
        int virtualResolution = 2048,
        int tileResolution = 64,
        int maxResidentTiles = 64,
        int coarseResolution = 32)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(virtualResolution);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tileResolution);
        if (virtualResolution % tileResolution != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(virtualResolution), "Virtual resolution must be a positive multiple of tile resolution.");
        }
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxResidentTiles);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(coarseResolution);

        _mesh = mesh;
        _worldToShadow = worldToShadow;
        VirtualResolution = virtualResolution;
        TileResolution = tileResolution;
        CoarseResolution = coarseResolution;
        _tileGridSize = virtualResolution / tileResolution;
        _maxResidentTiles = maxResidentTiles;
        _maxPendingRequests = maxResidentTiles;
        _tileDepth = new float[maxResidentTiles][];
        _residentKeys = new VirtualShadowTileKey[maxResidentTiles];
        _resident = new bool[maxResidentTiles];
        _lastUsed = new long[maxResidentTiles];
        _requests = new VirtualShadowTileKey[_maxPendingRequests];
        _coarseDepth = new float[checked(coarseResolution * coarseResolution)];
        _projectedVertices = new Vector3[_mesh.Vertices.Length];
        RebuildDepthData();
    }

    /// <summary>Gets visibility at a world-space vertex, queuing its fine tile when missing.</summary>
    /// <remarks>
    /// Call this during resident upload to use fine depth where available and coarse depth otherwise.
    /// The requested tile becomes available after a subsequent <see cref="Update"/> call.
    /// </remarks>
    public VirtualShadowSample GetVisibility(Vector3 worldPosition, float depthBias = 0.001f)
    {
        if (!TryProject(worldPosition, out Vector3 projected))
        {
            return new VirtualShadowSample(true, VirtualShadowResidency.OutsideShadow, 0f, 1f, default);
        }

        var key = GetTileKey(projected);
        int slot = FindResident(key);
        if (slot >= 0)
        {
            _lastUsed[slot] = ++_clock;
            float depth = Sample(_tileDepth[slot]!, GetLocalPixel(projected));
            return CreateSample(projected.Z, depth, depthBias, VirtualShadowResidency.Resident, key);
        }

        RequestTile(key);
        float coarseDepth = Sample(_coarseDepth, GetPixel(projected, CoarseResolution));
        return CreateSample(projected.Z, coarseDepth, depthBias, VirtualShadowResidency.CoarseFallback, key);
    }

    /// <summary>Requests the fine tile containing a world-space position.</summary>
    /// <returns>True when the tile is resident or its request is retained.</returns>
    public bool Request(Vector3 worldPosition)
    {
        if (!TryProject(worldPosition, out Vector3 projected))
        {
            return false;
        }
        return RequestTile(GetTileKey(projected));
    }

    /// <summary>Requests a valid virtual tile directly.</summary>
    /// <returns>True when the tile is resident or its request is retained.</returns>
    public bool RequestTile(VirtualShadowTileKey key)
    {
        if (!IsValidKey(key))
        {
            return false;
        }

        int residentSlot = FindResident(key);
        if (residentSlot >= 0)
        {
            _lastUsed[residentSlot] = ++_clock;
            return true;
        }

        for (int i = 0; i < _requestCount; i++)
        {
            if (_requests[i] == key)
            {
                return true;
            }
        }

        if (_requestCount == _requests.Length)
        {
            Array.Copy(_requests, 1, _requests, 0, _requestCount - 1);
            _requestCount--;
        }
        _requests[_requestCount++] = key;
        return true;
    }

    /// <summary>Rasterizes a bounded number of pending fine tiles.</summary>
    /// <returns>The number of tiles rasterized.</returns>
    public int Update()
    {
        int loadCount = Math.Min(Math.Max(0, MaxLoadsPerUpdate), _requestCount);
        int loaded = 0;
        for (int i = 0; i < loadCount; i++)
        {
            var key = _requests[0];
            Array.Copy(_requests, 1, _requests, 0, --_requestCount);

            int existing = FindResident(key);
            if (existing >= 0)
            {
                _lastUsed[existing] = ++_clock;
                continue;
            }

            int slot = FindFreeSlot();
            if (slot < 0)
            {
                slot = FindLruSlot();
                TotalTilesEvicted++;
            }
            else
            {
                ResidentTileCount++;
            }

            if (_tileDepth[slot] is null)
            {
                _tileDepth[slot] = new float[checked(TileResolution * TileResolution)];
            }
            _residentKeys[slot] = key;
            _resident[slot] = true;
            _lastUsed[slot] = ++_clock;
            RasterizeFineTile(key, _tileDepth[slot]!);
            TotalTilesLoaded++;
            loaded++;
        }
        return loaded;
    }

    /// <summary>Invalidates all fine tiles and rebuilds the coarse fallback, optionally changing the shadow projection.</summary>
    public void Invalidate(Matrix4x4? worldToShadow = null)
    {
        if (worldToShadow.HasValue)
        {
            _worldToShadow = worldToShadow.Value;
        }
        Array.Clear(_resident);
        Array.Clear(_lastUsed);
        _requestCount = 0;
        ResidentTileCount = 0;
        RebuildDepthData();
    }

    private void RebuildDepthData()
    {
        for (int i = 0; i < _projectedVertices.Length; i++)
        {
            _projectedVertices[i] = TransformToShadow(_mesh.Vertices[i].Position);
        }

        _finestLod = int.MaxValue;
        for (int i = 0; i < _mesh.Clusters.Length; i++)
        {
            _finestLod = Math.Min(_finestLod, checked((int)_mesh.Clusters[i].LodLevel));
        }
        if (_finestLod == int.MaxValue)
        {
            _finestLod = 0;
        }

        Array.Fill(_coarseDepth, 1f);
        RasterizeLod(_mesh.MaxLodLevel, _coarseDepth, CoarseResolution, 0, 0, CoarseResolution);
    }

    private bool TryProject(Vector3 worldPosition, out Vector3 projected)
    {
        projected = TransformToShadow(worldPosition);
        return IsInside(projected);
    }

    private Vector3 TransformToShadow(Vector3 position)
    {
        Vector4 clip = Vector4.Transform(new Vector4(position, 1f), _worldToShadow);
        if (MathF.Abs(clip.W) <= 1e-8f)
        {
            return new Vector3(float.NaN);
        }
        return new Vector3(clip.X / clip.W, clip.Y / clip.W, clip.Z / clip.W);
    }

    private static bool IsInside(Vector3 p) =>
        float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z) &&
        p.X >= 0f && p.X < 1f && p.Y >= 0f && p.Y < 1f && p.Z >= 0f && p.Z <= 1f;

    private VirtualShadowTileKey GetTileKey(Vector3 projected) =>
        new((int)(projected.X * _tileGridSize), (int)(projected.Y * _tileGridSize));

    private int FindResident(VirtualShadowTileKey key)
    {
        for (int i = 0; i < _resident.Length; i++)
        {
            if (_resident[i] && _residentKeys[i] == key)
            {
                return i;
            }
        }
        return -1;
    }

    private bool IsValidKey(VirtualShadowTileKey key) =>
        key.X >= 0 && key.X < _tileGridSize && key.Y >= 0 && key.Y < _tileGridSize;

    private int FindFreeSlot()
    {
        for (int i = 0; i < _resident.Length; i++)
        {
            if (!_resident[i])
            {
                return i;
            }
        }
        return -1;
    }

    private int FindLruSlot()
    {
        int slot = 0;
        for (int i = 1; i < _lastUsed.Length; i++)
        {
            if (_lastUsed[i] < _lastUsed[slot])
            {
                slot = i;
            }
        }
        return slot;
    }

    private void RasterizeFineTile(VirtualShadowTileKey key, float[] depth)
    {
        Array.Fill(depth, 1f);
        RasterizeLod(_finestLod, depth, TileResolution, key.X * TileResolution, key.Y * TileResolution, VirtualResolution);
    }

    private void RasterizeLod(int lod, float[] depth, int resolution, int pixelOriginX, int pixelOriginY, int coordinateScale)
    {
        var clusters = _mesh.Clusters;
        var indices = _mesh.Indices;
        for (int c = 0; c < clusters.Length; c++)
        {
            ref readonly var cluster = ref clusters[c];
            if (cluster.LodLevel != (uint)lod)
            {
                continue;
            }

            ulong end = (ulong)cluster.IndexOffset + (ulong)cluster.TriangleCount * 3UL;
            if (end > (ulong)indices.Length)
            {
                continue;
            }

            for (uint triangle = 0; triangle < cluster.TriangleCount; triangle++)
            {
                int indexOffset = checked((int)(cluster.IndexOffset + triangle * 3u));
                uint i0 = indices[indexOffset];
                uint i1 = indices[indexOffset + 1];
                uint i2 = indices[indexOffset + 2];
                if (i0 >= _projectedVertices.Length || i1 >= _projectedVertices.Length || i2 >= _projectedVertices.Length)
                {
                    continue;
                }
                RasterizeTriangle(_projectedVertices[i0], _projectedVertices[i1], _projectedVertices[i2],
                    depth, resolution, pixelOriginX, pixelOriginY, coordinateScale);
            }
        }
    }

    private static void RasterizeTriangle(
        Vector3 a,
        Vector3 b,
        Vector3 c,
        float[] depth,
        int resolution,
        int pixelOriginX,
        int pixelOriginY,
        int coordinateScale)
    {
        if (!float.IsFinite(a.X) || !float.IsFinite(a.Y) || !float.IsFinite(a.Z) ||
            !float.IsFinite(b.X) || !float.IsFinite(b.Y) || !float.IsFinite(b.Z) ||
            !float.IsFinite(c.X) || !float.IsFinite(c.Y) || !float.IsFinite(c.Z))
        {
            return;
        }

        float ax = a.X * coordinateScale;
        float ay = a.Y * coordinateScale;
        float bx = b.X * coordinateScale;
        float by = b.Y * coordinateScale;
        float cx = c.X * coordinateScale;
        float cy = c.Y * coordinateScale;
        float area = Edge(ax, ay, bx, by, cx, cy);
        if (MathF.Abs(area) <= 1e-8f)
        {
            return;
        }

        float minScreenX = MathF.Max(pixelOriginX, MathF.Min(ax, MathF.Min(bx, cx)));
        float maxScreenX = MathF.Min(pixelOriginX + resolution - 0.5f, MathF.Max(ax, MathF.Max(bx, cx)));
        float minScreenY = MathF.Max(pixelOriginY, MathF.Min(ay, MathF.Min(by, cy)));
        float maxScreenY = MathF.Min(pixelOriginY + resolution - 0.5f, MathF.Max(ay, MathF.Max(by, cy)));
        if (minScreenX > maxScreenX || minScreenY > maxScreenY)
        {
            return;
        }
        int minX = (int)MathF.Floor(minScreenX) - pixelOriginX;
        int maxX = (int)MathF.Floor(maxScreenX) - pixelOriginX;
        int minY = (int)MathF.Floor(minScreenY) - pixelOriginY;
        int maxY = (int)MathF.Floor(maxScreenY) - pixelOriginY;

        for (int y = minY; y <= maxY; y++)
        {
            float py = y + pixelOriginY + 0.5f;
            for (int x = minX; x <= maxX; x++)
            {
                float px = x + pixelOriginX + 0.5f;
                float w0 = Edge(bx, by, cx, cy, px, py) / area;
                float w1 = Edge(cx, cy, ax, ay, px, py) / area;
                float w2 = 1f - w0 - w1;
                if (w0 < 0f || w1 < 0f || w2 < 0f)
                {
                    continue;
                }

                float fragmentDepth = a.Z * w0 + b.Z * w1 + c.Z * w2;
                int offset = y * resolution + x;
                if (fragmentDepth >= 0f && fragmentDepth <= 1f && fragmentDepth < depth[offset])
                {
                    depth[offset] = fragmentDepth;
                }
            }
        }
    }

    private static float Edge(float ax, float ay, float bx, float by, float px, float py) =>
        (px - ax) * (by - ay) - (py - ay) * (bx - ax);

    private int GetLocalPixel(Vector3 projected)
    {
        int x = (int)(projected.X * VirtualResolution) % TileResolution;
        int y = (int)(projected.Y * VirtualResolution) % TileResolution;
        return y * TileResolution + x;
    }

    private static int GetPixel(Vector3 projected, int resolution)
    {
        int x = Math.Clamp((int)(projected.X * resolution), 0, resolution - 1);
        int y = Math.Clamp((int)(projected.Y * resolution), 0, resolution - 1);
        return y * resolution + x;
    }

    private static float Sample(float[] depth, int pixel) => depth[pixel];

    private static VirtualShadowSample CreateSample(
        float receiverDepth,
        float occluderDepth,
        float depthBias,
        VirtualShadowResidency residency,
        VirtualShadowTileKey key) =>
        new(receiverDepth <= occluderDepth + MathF.Max(0f, depthBias), residency, receiverDepth, occluderDepth, key);
}
