using System.Numerics;
using Aibou.Content.VirtualGeometry;

namespace Aibou.Rendering.VirtualGeometry;

/// <summary>Fixed page budget with pinned roots and atomic, frustum-wide LOD transitions.</summary>
public sealed class VirtualGeometryPagePool
{
    /// <summary>Page is resident.</summary>
    public const uint FlagResident = 1u;
    /// <summary>All direct child pages are resident.</summary>
    public const uint FlagAllChildrenResident = 2u;

    private readonly VirtualGeometryMesh _mesh;
    private readonly uint[] _flags;
    private readonly int[] _slots;
    private readonly ulong[] _lastUse;
    private readonly bool[] _visible;
    private readonly int[] _needed;
    private readonly int[] _missing;
    private readonly float[] _error;
    private ulong _frame;

    /// <summary>Cooked page layout.</summary>
    public VirtualGeometryPageTable PageTable { get; }
    /// <summary>Maximum number of pages, including roots.</summary>
    public int MaxResidentPages { get; }
    /// <summary>Upload throttle. Zero freezes admission, not visibility.</summary>
    public int MaxLoadsPerFrame { get; set; } = 8;
    /// <summary>Current resident page count.</summary>
    public int ResidentPageCount { get; private set; }
    /// <summary>Minimum safe page budget.</summary>
    public int RootPageCount => PageTable.RootPageCount;
    /// <summary>Total cooked pages.</summary>
    public int TotalPageCount => PageTable.Pages.Length;
    /// <summary>Missing pages of the desired cut before admission, including over-budget demand.</summary>
    public int PageFaultsLastFrame { get; private set; }
    /// <summary>Admissions since initialization, excluding pinned roots.</summary>
    public long TotalPagesLoaded { get; private set; }
    /// <summary>Pages retired under pressure.</summary>
    public long TotalPagesEvicted { get; private set; }
    /// <summary>Logical index bytes held by all resident pages.</summary>
    public ulong ResidentIndexBytes { get; private set; }
    /// <summary>True until changed residency flags have been consumed.</summary>
    public bool IsDirty { get; private set; } = true;
    /// <summary>Per-page residency and dependency bits.</summary>
    public ReadOnlySpan<uint> GpuPageFlags => _flags;
    internal int Slot(uint page) => _slots[page];
    /// <summary>Coarsest level meeting the screen-space error target.</summary>
    public int DesiredLod { get; private set; }
    /// <summary>Complete visible level selected after admission.</summary>
    public int SelectedLod { get; private set; }
    /// <summary>Largest projected cluster error of the selected cut, in pixels.</summary>
    public float SelectedErrorPixels => _error[SelectedLod];

    /// <summary>Creates a pool. A budget that cannot hold the roots is rejected.</summary>
    public VirtualGeometryPagePool(VirtualGeometryMesh mesh, VirtualGeometryPageTable pageTable, int maxResidentPages)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(pageTable);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxResidentPages, Math.Max(1, pageTable.RootPageCount));
        _mesh = mesh;
        PageTable = pageTable;
        MaxResidentPages = Math.Min(maxResidentPages, TotalPageCount);
        _flags = new uint[TotalPageCount];
        _slots = new int[TotalPageCount];
        Array.Fill(_slots, -1);
        _lastUse = new ulong[TotalPageCount];
        _visible = new bool[TotalPageCount];
        _needed = new int[mesh.MaxLodLevel + 1];
        _missing = new int[_needed.Length];
        _error = new float[_needed.Length];
        SelectedLod = DesiredLod = mesh.MaxLodLevel;
        foreach (var page in pageTable.Pages)
        {
            if (page.IsRootPage)
            {
                _flags[page.PageId] = FlagResident;
                _slots[page.PageId] = ResidentPageCount;
                ResidentPageCount++;
                ResidentIndexBytes += page.IndexByteCount;
            }
        }
        RebuildFlags();
    }

    /// <summary>Evaluates a perspective view without frustum rejection.</summary>
    public void UpdateStreaming(Vector3 cameraPosition, float errorThresholdPixels, float projScaleY) =>
        UpdateStreaming(cameraPosition, errorThresholdPixels, projScaleY, false);

    internal void UpdateStreaming(Vector3 cameraPosition, float errorThresholdPixels, float projScaleY,
        bool isOrthographic, FrustumPlanes frustum = default)
    {
        if (!float.IsFinite(errorThresholdPixels) || errorThresholdPixels < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(errorThresholdPixels));
        }
        ArgumentOutOfRangeException.ThrowIfNegative(MaxLoadsPerFrame);
        _frame++;
        Array.Clear(_needed);
        Array.Clear(_missing);
        Array.Clear(_error);
        Array.Clear(_visible);
        var pages = PageTable.Pages;
        foreach (var page in pages)
        {
            uint lod = page.LodLevel;
            for (uint i = page.FirstCluster; i < page.FirstCluster + page.ClusterCount; i++)
            {
                ref readonly var c = ref _mesh.Clusters[i];
                if (!frustum.IntersectsSphere(c.BoundsCenter, c.BoundsRadius))
                {
                    continue;
                }
                _visible[page.PageId] = true;
                float distance = isOrthographic ? 1 : MathF.Max(0.25f, Vector3.Distance(cameraPosition, c.BoundsCenter) - c.BoundsRadius);
                _error[lod] = MathF.Max(_error[lod], c.SelfError * projScaleY / distance);
            }
            if (_visible[page.PageId])
            {
                _needed[lod]++;
                if ((_flags[page.PageId] & FlagResident) == 0)
                {
                    _missing[lod]++;
                }
            }
        }

        DesiredLod = _mesh.MaxLodLevel;
        while (DesiredLod > 0 && _error[DesiredLod] > errorThresholdPixels)
        {
            DesiredLod--;
        }
        PageFaultsLastFrame = _missing[DesiredLod];
        int target = DesiredLod;
        while (target < _mesh.MaxLodLevel && _needed[target] > MaxResidentPages - RootPageCount)
        {
            target++;
        }

        // Protect the entire target before admitting any page. Never churn an infeasible cut.
        foreach (var page in pages)
        {
            if (page.LodLevel == target && _visible[page.PageId])
            {
                _lastUse[page.PageId] = _frame;
            }
        }
        int loads = 0;
        for (int p = 0; p < pages.Length && loads < MaxLoadsPerFrame && _missing[target] > 0; p++)
        {
            if (_lastUse[p] != _frame || (_flags[p] & FlagResident) != 0)
            {
                continue;
            }
            int slot = ResidentPageCount;
            if (ResidentPageCount == MaxResidentPages)
            {
                int victim = -1;
                for (int j = 0; j < pages.Length; j++)
                {
                    if (!pages[j].IsRootPage && (_flags[j] & FlagResident) != 0 && _lastUse[j] != _frame &&
                        (victim < 0 || _lastUse[j] < _lastUse[victim]))
                    {
                        victim = j;
                    }
                }
                if (victim < 0)
                {
                    break;
                }
                _flags[victim] = 0;
                slot = _slots[victim];
                _slots[victim] = -1;
                if (_visible[victim])
                {
                    _missing[pages[victim].LodLevel]++;
                }
                ResidentIndexBytes -= pages[victim].IndexByteCount;
                ResidentPageCount--;
                TotalPagesEvicted++;
            }
            _flags[p] = FlagResident;
            _slots[p] = slot;
            _missing[target]--;
            ResidentIndexBytes += pages[p].IndexByteCount;
            ResidentPageCount++;
            TotalPagesLoaded++;
            loads++;
        }

        SelectedLod = target;
        while (SelectedLod < _mesh.MaxLodLevel && _missing[SelectedLod] > 0)
        {
            SelectedLod++;
        }
        if (loads > 0)
        {
            RebuildFlags();
            IsDirty = true;
        }
    }

    /// <summary>Acknowledges consumption of the current residency state.</summary>
    public void MarkUploaded() => IsDirty = false;

    private void RebuildFlags()
    {
        for (int p = 0; p < _flags.Length; p++)
        {
            _flags[p] &= FlagResident;
            var children = PageTable.ChildPagesByPage[p];
            bool complete = children.Length != 0;
            foreach (uint child in children)
            {
                complete &= (_flags[child] & FlagResident) != 0;
            }
            if (complete)
            {
                _flags[p] |= FlagAllChildrenResident;
            }
        }
    }
}
