using System.Numerics;
using Aibou.Content.VirtualGeometry;

namespace Aibou.Rendering.VirtualGeometry;

/// <summary>
/// Manages fixed-budget LRU residency for streamable virtualized geometry pages, guaranteeing pinned root pages and crack-free coarse-parent fallback while finer pages stream in.
/// </summary>
public sealed class VirtualGeometryPagePool
{
    /// <summary>The constant flag resident value.</summary>
    public const uint FlagResident = 1u << 0;
    /// <summary>The constant flag all children resident value.</summary>
    public const uint FlagAllChildrenResident = 1u << 1;

    private readonly VirtualGeometryMesh _mesh;
    private readonly VirtualGeometryPageTable _pageTable;
    private readonly bool[] _resident;
    private readonly ulong[] _lastUsedFrame;
    private readonly uint[] _gpuPageFlags;
    private readonly bool[] _requestedScratch;
    private readonly uint[] _requestQueue;
    private int _requestCount;
    private ulong _frameCounter;

    /// <summary>Gets the page table.</summary>
    public VirtualGeometryPageTable PageTable => _pageTable;
    /// <summary>Gets the max resident pages.</summary>
    public int MaxResidentPages { get; }
    /// <summary>Gets or sets the max loads per frame.</summary>
    public int MaxLoadsPerFrame { get; set; } = 8;
    /// <summary>Gets or sets the resident page count.</summary>
    public int ResidentPageCount { get; private set; }
    /// <summary>Gets the root page count.</summary>
    public int RootPageCount => _pageTable.RootPageCount;
    /// <summary>Gets the total page count.</summary>
    public int TotalPageCount => _pageTable.Pages.Length;
    /// <summary>Gets or sets the page faults last frame.</summary>
    public int PageFaultsLastFrame { get; private set; }
    /// <summary>Gets or sets the total pages loaded.</summary>
    public long TotalPagesLoaded { get; private set; }
    /// <summary>Gets or sets the total pages evicted.</summary>
    public long TotalPagesEvicted { get; private set; }
    /// <summary>Gets or sets the resident index bytes.</summary>
    public ulong ResidentIndexBytes { get; private set; }
    /// <summary>Gets or sets the is dirty.</summary>
    public bool IsDirty { get; private set; } = true;

    /// <summary>Gets the GPU page flags.</summary>
    public ReadOnlySpan<uint> GpuPageFlags => _gpuPageFlags;

    /// <summary>Initializes a new instance of <see cref="VirtualGeometryPagePool"/>.</summary>
    public VirtualGeometryPagePool(VirtualGeometryMesh mesh, VirtualGeometryPageTable pageTable, int maxResidentPages)
    {
        _mesh = mesh;
        _pageTable = pageTable;
        int totalPages = pageTable.Pages.Length;
        MaxResidentPages = System.Math.Max(pageTable.RootPageCount, System.Math.Min(maxResidentPages, System.Math.Max(1, totalPages)));

        _resident = new bool[totalPages];
        _lastUsedFrame = new ulong[totalPages];
        _gpuPageFlags = new uint[System.Math.Max(1, totalPages)];
        _requestedScratch = new bool[totalPages];
        _requestQueue = new uint[totalPages];

        // Pin all root (coarsest LOD) pages resident from Frame 0 so the mesh is always watertight
        for (int p = 0; p < totalPages; p++)
        {
            if (pageTable.Pages[p].IsRootPage)
            {
                _resident[p] = true;
                _lastUsedFrame[p] = ulong.MaxValue;
                ResidentPageCount++;
                ResidentIndexBytes += pageTable.Pages[p].IndexByteCount;
            }
        }

        RebuildGpuFlags();
    }

    /// <summary>
    /// Evaluates desired pages for the current camera view, records page faults for missing finer pages, and streams up to <see cref="MaxLoadsPerFrame"/> pages using LRU eviction within <see cref="MaxResidentPages"/>.
    /// Zero managed allocations in steady state.
    /// </summary>
    public void UpdateStreaming(Vector3 cameraPosition, float errorThresholdPixels, float projScaleY)
        => UpdateStreaming(cameraPosition, errorThresholdPixels, projScaleY, isOrthographic: false);

    internal void UpdateStreaming(Vector3 cameraPosition, float errorThresholdPixels, float projScaleY, bool isOrthographic)
    {
        _frameCounter++;
        Array.Clear(_requestedScratch);
        _requestCount = 0;
        PageFaultsLastFrame = 0;

        var clusters = _mesh.Clusters;
        var pages = _pageTable.Pages;

        // 1. Identify which pages are needed by the screen-space DAG cut
        for (int i = 0; i < clusters.Length; i++)
        {
            ref readonly var c = ref clusters[i];
            uint pageId = c.Reserved;
            if (pageId >= (uint)pages.Length)
            {
                continue;
            }

            float selfDist = MathF.Max(0.25f, Vector3.Distance(cameraPosition, c.BoundsCenter) - c.BoundsRadius);
            float selfPx = isOrthographic
                ? c.SelfError * projScaleY
                : (c.SelfError * projScaleY) / selfDist;
            float parentPx = c.ParentError >= 1e30f
                ? 1e30f
                : isOrthographic
                    ? c.ParentError * projScaleY
                    : (c.ParentError * projScaleY) / MathF.Max(0.25f, Vector3.Distance(cameraPosition, c.ParentBoundsCenter) - c.ParentBoundsRadius);

            // A cluster's page is needed if the cut wants this cluster or a finer descendant
            bool wantedByCut = selfPx <= errorThresholdPixels && parentPx > errorThresholdPixels;
            bool finerNeeded = selfPx > errorThresholdPixels && parentPx > errorThresholdPixels;
            if (!wantedByCut && !finerNeeded)
            {
                continue;
            }

            if (_resident[pageId])
            {
                if (!pages[pageId].IsRootPage)
                {
                    _lastUsedFrame[pageId] = _frameCounter;
                }
            }
            else if (!_requestedScratch[pageId])
            {
                // Stream top-down: only fault in a page once its parent page is resident
                uint parentPage = _pageTable.ParentPageByPage[pageId];
                if (parentPage == uint.MaxValue || _resident[parentPage])
                {
                    _requestedScratch[pageId] = true;
                    _requestQueue[_requestCount++] = pageId;
                    PageFaultsLastFrame++;
                }
            }
        }

        if (_requestCount == 0)
        {
            return;
        }

        // 2. Service up to MaxLoadsPerFrame page faults, evicting LRU non-root pages when at budget
        int loads = System.Math.Min(MaxLoadsPerFrame, _requestCount);
        bool changed = false;

        for (int r = 0; r < loads; r++)
        {
            uint targetPage = _requestQueue[r];
            if (_resident[targetPage])
            {
                continue;
            }

            if (ResidentPageCount >= MaxResidentPages)
            {
                int victim = FindLruEvictionVictim();
                if (victim < 0)
                {
                    break;
                }

                _resident[victim] = false;
                ResidentPageCount--;
                ResidentIndexBytes -= pages[victim].IndexByteCount;
                TotalPagesEvicted++;
                changed = true;
            }

            _resident[targetPage] = true;
            _lastUsedFrame[targetPage] = _frameCounter;
            ResidentPageCount++;
            ResidentIndexBytes += pages[targetPage].IndexByteCount;
            TotalPagesLoaded++;
            changed = true;
        }

        if (changed)
        {
            RebuildGpuFlags();
            IsDirty = true;
        }
    }

    /// <summary>Marks the page as uploaded and available for GPU use.</summary>
    public void MarkUploaded() => IsDirty = false;

    private int FindLruEvictionVictim()
    {
        var pages = _pageTable.Pages;
        int victim = -1;
        ulong oldest = ulong.MaxValue;

        for (int p = 0; p < pages.Length; p++)
        {
            if (!_resident[p] || pages[p].IsRootPage)
            {
                continue;
            }

            if (_lastUsedFrame[p] == _frameCounter)
            {
                continue; // Do not evict a page actively needed this frame
            }

            // Prefer evicting leaf pages whose children are not resident so parent-child residency stays top-down
            bool hasResidentChild = false;
            var children = _pageTable.ChildPagesByPage[p];
            for (int c = 0; c < children.Length; c++)
            {
                if (_resident[children[c]])
                {
                    hasResidentChild = true;
                    break;
                }
            }
            if (hasResidentChild)
            {
                continue;
            }

            if (_lastUsedFrame[p] < oldest)
            {
                oldest = _lastUsedFrame[p];
                victim = p;
            }
        }

        return victim;
    }

    private void RebuildGpuFlags()
    {
        var pages = _pageTable.Pages;
        for (int p = 0; p < pages.Length; p++)
        {
            uint flags = 0u;
            if (_resident[p])
            {
                flags |= FlagResident;
            }

            var children = _pageTable.ChildPagesByPage[p];
            bool allChildrenResident = children.Length > 0;
            for (int c = 0; c < children.Length; c++)
            {
                if (!_resident[children[c]])
                {
                    allChildrenResident = false;
                    break;
                }
            }

            if (allChildrenResident)
            {
                flags |= FlagAllChildrenResident;
            }

            _gpuPageFlags[p] = flags;
        }
    }
}
