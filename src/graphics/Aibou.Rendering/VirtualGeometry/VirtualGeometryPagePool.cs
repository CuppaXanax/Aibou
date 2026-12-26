using System.Numerics;
using Aibou.Content.VirtualGeometry;
using Aibou.Core.Math;

namespace Aibou.Rendering.VirtualGeometry;

/// <summary>Fixed page budget with pinned roots and atomic, per-group LOD transitions.</summary>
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
    private readonly float[] _clusterError;
    private readonly bool[] _clusterVisible;
    private readonly bool[] _clusterSelected;
    private readonly uint[] _clusterPage;
    private readonly RefinementGroup[] _refinementGroups;
    private readonly int[][] _groupsByParentLod;
    private readonly int[] _refinementGroupByParentCluster;
    private readonly bool[] _requestedSelected;
    private readonly bool[] _groupRequested;
    private readonly bool[] _groupFrontierResident;
    private readonly int[] _groupHeap;
    private readonly float[] _groupPriority;
    private readonly bool[] _pageDemand;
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
    /// <summary>Missing pages of the requested selection before admission.</summary>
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
    internal bool IsClusterSelected(uint clusterIndex) => _clusterSelected[clusterIndex];
    internal bool HasSelectedClusterInPage(VirtualGeometryPage page)
    {
        for (uint i = page.FirstCluster; i < page.FirstCluster + page.ClusterCount; i++)
        {
            if (_clusterSelected[i])
            {
                return true;
            }
        }
        return false;
    }
    /// <summary>Coarsest level meeting the screen-space error target.</summary>
    public int DesiredLod { get; private set; }
    /// <summary>Finest level present in the selected cut, or the uniform level when the cut is uniform.</summary>
    public int SelectedLod { get; private set; }
    /// <summary>Largest projected cluster error of the selected cut, in pixels.</summary>
    public float SelectedErrorPixels { get; private set; }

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
        _clusterError = new float[mesh.Clusters.Length];
        _clusterVisible = new bool[mesh.Clusters.Length];
        _clusterSelected = new bool[mesh.Clusters.Length];
        _clusterPage = new uint[mesh.Clusters.Length];
        (_refinementGroups, _groupsByParentLod) = BuildRefinementGroups(mesh);
        _refinementGroupByParentCluster = new int[mesh.Clusters.Length];
        Array.Fill(_refinementGroupByParentCluster, -1);
        for (int groupIndex = 0; groupIndex < _refinementGroups.Length; groupIndex++)
        {
            foreach (uint parent in _refinementGroups[groupIndex].Parents)
            {
                _refinementGroupByParentCluster[parent] = groupIndex;
            }
        }
        _requestedSelected = new bool[mesh.Clusters.Length];
        _groupRequested = new bool[_refinementGroups.Length];
        _groupFrontierResident = new bool[_refinementGroups.Length];
        _groupHeap = new int[_refinementGroups.Length];
        _groupPriority = new float[_refinementGroups.Length];
        _pageDemand = new bool[TotalPageCount];
        foreach (var page in pageTable.Pages)
        {
            for (uint i = page.FirstCluster; i < page.FirstCluster + page.ClusterCount; i++)
            {
                _clusterPage[i] = page.PageId;
                if (IsRootCluster(checked((int)i)))
                {
                    _clusterSelected[i] = true;
                }
            }
        }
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
        bool isOrthographic, FrustumPlanes frustum = default, ReadOnlySpan<BoundingSphere> clusterBoundsOverride = default)
    {
        if (!float.IsFinite(errorThresholdPixels) || errorThresholdPixels < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(errorThresholdPixels));
        }
        ArgumentOutOfRangeException.ThrowIfNegative(MaxLoadsPerFrame);
        bool useBoundsOverride = clusterBoundsOverride.Length == _mesh.Clusters.Length;
        _frame++;
        Array.Clear(_needed);
        Array.Clear(_missing);
        Array.Clear(_error);
        Array.Clear(_visible);
        Array.Clear(_clusterError);
        Array.Clear(_clusterVisible);
        var pages = PageTable.Pages;
        foreach (var page in pages)
        {
            uint lod = page.LodLevel;
            for (uint i = page.FirstCluster; i < page.FirstCluster + page.ClusterCount; i++)
            {
                ref readonly var c = ref _mesh.Clusters[i];
                Vector3 center = useBoundsOverride ? clusterBoundsOverride[(int)i].Center : c.BoundsCenter;
                float radius = useBoundsOverride ? clusterBoundsOverride[(int)i].Radius : c.BoundsRadius;
                if (!frustum.IntersectsSphere(center, radius))
                {
                    continue;
                }
                _visible[page.PageId] = true;
                _clusterVisible[i] = true;
                float distance = isOrthographic ? 1 : MathF.Max(0.25f, Vector3.Distance(cameraPosition, center) - radius);
                float pixelError = c.SelfError * projScaleY / distance;
                _error[lod] = MathF.Max(_error[lod], pixelError);
                _clusterError[i] = pixelError;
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
        PlanRequestedCut(errorThresholdPixels, respectBudget: false);
        bool allVisibleGroupsRequestUniformCut = TryGetUniformRequestedLod(out int requestedUniformLod);
        int target = requestedUniformLod;
        if (!allVisibleGroupsRequestUniformCut)
        {
            target = DesiredLod;
        }
        int missingAdmissions;
        if (allVisibleGroupsRequestUniformCut)
        {
            PageFaultsLastFrame = _missing[requestedUniformLod];
            while (target < _mesh.MaxLodLevel && _needed[target] > MaxResidentPages - RootPageCount)
            {
                target++;
            }

            // Preserve direct complete-level admission when one uniform cut is requested.
            foreach (var page in pages)
            {
                if (page.LodLevel == target && _visible[page.PageId])
                {
                    _lastUse[page.PageId] = _frame;
                }
            }
            missingAdmissions = _missing[target];
        }
        else
        {
            PlanRequestedCut(errorThresholdPixels, respectBudget: true);
            Array.Clear(_pageDemand);
            foreach (var page in pages)
            {
                if (page.IsRootPage)
                {
                    _pageDemand[page.PageId] = true;
                }
            }
            for (int cluster = 0; cluster < _requestedSelected.Length; cluster++)
            {
                if (_requestedSelected[cluster] || _clusterSelected[cluster])
                {
                    _pageDemand[_clusterPage[cluster]] = true;
                }
            }
            missingAdmissions = 0;
            for (int page = 0; page < pages.Length; page++)
            {
                if (_pageDemand[page])
                {
                    _lastUse[page] = _frame;
                    if ((_flags[page] & FlagResident) == 0)
                    {
                        missingAdmissions++;
                    }
                }
            }
            PageFaultsLastFrame = missingAdmissions;
        }

        /*
         * Selection is rebuilt after this shared bounded-admission loop. Uniform cuts keep
         * their legacy level fallback; mixed cuts transition only complete resident groups.
         */

        int loads = 0;
        for (int p = 0; p < pages.Length && loads < MaxLoadsPerFrame && missingAdmissions > 0; p++)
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
            if (allVisibleGroupsRequestUniformCut)
            {
                _missing[target]--;
            }
            missingAdmissions--;
            ResidentIndexBytes += pages[p].IndexByteCount;
            ResidentPageCount++;
            TotalPagesLoaded++;
            loads++;
        }

        if (loads > 0)
        {
            RebuildFlags();
            IsDirty = true;
        }
        if (allVisibleGroupsRequestUniformCut)
        {
            SelectedLod = target;
            while (SelectedLod < _mesh.MaxLodLevel && _missing[SelectedLod] > 0)
            {
                SelectedLod++;
            }
            RebuildUniformSelection(SelectedLod);
        }
        else
        {
            RebuildSpatialSelection();
        }
    }

    internal void SelectView(Vector3 cameraPosition, float errorThresholdPixels, float projScaleY, bool isOrthographic,
        ReadOnlySpan<BoundingSphere> clusterBoundsOverride = default)
    {
        if (!float.IsFinite(errorThresholdPixels) || errorThresholdPixels < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(errorThresholdPixels));
        }

        bool useBoundsOverride = clusterBoundsOverride.Length == _mesh.Clusters.Length;
        Array.Clear(_error);
        Array.Clear(_visible);
        Array.Clear(_clusterError);
        Array.Clear(_clusterVisible);
        foreach (var page in PageTable.Pages)
        {
            for (uint clusterIndex = page.FirstCluster; clusterIndex < page.FirstCluster + page.ClusterCount; clusterIndex++)
            {
                ref readonly var cluster = ref _mesh.Clusters[clusterIndex];
                Vector3 center = useBoundsOverride ? clusterBoundsOverride[(int)clusterIndex].Center : cluster.BoundsCenter;
                float radius = useBoundsOverride ? clusterBoundsOverride[(int)clusterIndex].Radius : cluster.BoundsRadius;
                _visible[page.PageId] = true;
                _clusterVisible[clusterIndex] = true;
                float distance = isOrthographic ? 1f :
                    MathF.Max(0.25f, Vector3.Distance(cameraPosition, center) - radius);
                float pixelError = cluster.SelfError * projScaleY / distance;
                _error[cluster.LodLevel] = MathF.Max(_error[cluster.LodLevel], pixelError);
                _clusterError[clusterIndex] = pixelError;
            }
        }

        DesiredLod = _mesh.MaxLodLevel;
        while (DesiredLod > 0 && _error[DesiredLod] > errorThresholdPixels)
        {
            DesiredLod--;
        }

        PlanRequestedCut(errorThresholdPixels, respectBudget: false);
        RebuildSpatialSelection();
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

    private static (RefinementGroup[] Groups, int[][] GroupsByParentLod) BuildRefinementGroups(
        VirtualGeometryMesh mesh)
    {
        var groupsByLod = new List<int>[mesh.MaxLodLevel + 1];
        for (int lod = 1; lod <= mesh.MaxLodLevel; lod++)
        {
            groupsByLod[lod] = [];
        }
        var childrenByGroup = new Dictionary<(uint Lod, uint GroupId), List<uint>>();
        for (int child = 0; child < mesh.Clusters.Length; child++)
        {
            ref readonly var cluster = ref mesh.Clusters[child];
            if (cluster.LodLevel >= (uint)mesh.MaxLodLevel)
            {
                continue;
            }
            var key = (cluster.LodLevel, cluster.GroupId);
            if (!childrenByGroup.TryGetValue(key, out List<uint>? children))
            {
                children = [];
                childrenByGroup.Add(key, children);
            }
            children.Add((uint)child);
        }
        var groups = new List<RefinementGroup>();
        foreach (var (key, childList) in childrenByGroup)
        {
            uint[] children = childList.ToArray();
            var parentSet = new HashSet<uint>();
            foreach (uint child in children)
            {
                parentSet.UnionWith(mesh.ParentClustersByCluster[child]);
            }
            uint[] parents = parentSet.Order().ToArray();
            int index = groups.Count;
            groups.Add(new RefinementGroup(parents, children));
            groupsByLod[key.Lod + 1].Add(index);
        }
        var groupsByParentLod = new int[groupsByLod.Length][];
        for (int lod = 1; lod < groupsByLod.Length; lod++)
        {
            groupsByParentLod[lod] = groupsByLod[lod].ToArray();
        }
        return (groups.ToArray(), groupsByParentLod);
    }

    private void PlanRequestedCut(float threshold, bool respectBudget)
    {
        Array.Clear(_requestedSelected);
        Array.Clear(_groupRequested);
        foreach (var page in PageTable.Pages)
        {
            for (uint cluster = page.FirstCluster; cluster < page.FirstCluster + page.ClusterCount; cluster++)
            {
                _requestedSelected[cluster] = IsRootCluster(checked((int)cluster));
            }
        }
        int demandedPages = respectBudget ? InitializePlanningPageDemand() : 0;

        for (int parentLod = _mesh.MaxLodLevel; parentLod > 0; parentLod--)
        {
            int[] groups = _groupsByParentLod[parentLod];
            if (groups.Length == 0)
            {
                continue;
            }
            int heapCount = 0;
            foreach (int groupIndex in groups)
            {
                if (!IsGroupSelected(_refinementGroups[groupIndex], _requestedSelected))
                {
                    continue;
                }
                float error = GroupProjectedError(_refinementGroups[groupIndex]);
                if (error > threshold)
                {
                    _groupPriority[groupIndex] = error;
                    PushGroup(ref heapCount, groupIndex);
                }
            }
            while (heapCount > 0)
            {
                int groupIndex = PopGroup(ref heapCount);
                RefinementGroup group = _refinementGroups[groupIndex];
                if (!IsGroupSelected(group, _requestedSelected))
                {
                    continue;
                }
                foreach (uint parent in group.Parents)
                {
                    _requestedSelected[parent] = false;
                }
                foreach (uint child in group.Children)
                {
                    _requestedSelected[child] = true;
                }
                if (respectBudget)
                {
                    int candidateDemand = RefreshGroupPageDemand(group, demandedPages);
                    if (candidateDemand <= MaxResidentPages)
                    {
                        demandedPages = candidateDemand;
                        _groupRequested[groupIndex] = true;
                        continue;
                    }
                    foreach (uint parent in group.Parents)
                    {
                        _requestedSelected[parent] = true;
                    }
                    foreach (uint child in group.Children)
                    {
                        _requestedSelected[child] = false;
                    }
                    _ = RefreshGroupPageDemand(group, demandedPages);
                }
                else
                {
                    _groupRequested[groupIndex] = true;
                }
            }
        }
    }

    private void PushGroup(ref int count, int groupIndex)
    {
        int position = count++;
        while (position > 0)
        {
            int parentPosition = (position - 1) / 2;
            int parentIndex = _groupHeap[parentPosition];
            if (_groupPriority[parentIndex] > _groupPriority[groupIndex] ||
                (_groupPriority[parentIndex] == _groupPriority[groupIndex] && parentIndex < groupIndex))
            {
                break;
            }
            _groupHeap[position] = parentIndex;
            position = parentPosition;
        }
        _groupHeap[position] = groupIndex;
    }

    private int PopGroup(ref int count)
    {
        int result = _groupHeap[0];
        int last = _groupHeap[--count];
        if (count == 0)
        {
            return result;
        }
        int position = 0;
        while (true)
        {
            int left = position * 2 + 1;
            if (left >= count)
            {
                break;
            }
            int right = left + 1;
            int best = right < count && HasHigherGroupPriority(_groupHeap[right], _groupHeap[left])
                ? right
                : left;
            if (!HasHigherGroupPriority(_groupHeap[best], last))
            {
                break;
            }
            _groupHeap[position] = _groupHeap[best];
            position = best;
        }
        _groupHeap[position] = last;
        return result;
    }

    private bool HasHigherGroupPriority(int left, int right) =>
        _groupPriority[left] > _groupPriority[right] ||
        (_groupPriority[left] == _groupPriority[right] && left < right);

    private static bool IsGroupSelected(RefinementGroup group, bool[] selected)
    {
        foreach (uint parent in group.Parents)
        {
            if (!selected[parent])
            {
                return false;
            }
        }
        return true;
    }

    private bool IsRootCluster(int cluster) =>
        _mesh.ParentClustersByCluster.Length == 0 || _mesh.ParentClustersByCluster[cluster].Length == 0;

    private float GroupProjectedError(RefinementGroup group)
    {
        float error = 0;
        foreach (uint parent in group.Parents)
        {
            if (_clusterVisible[parent])
            {
                error = MathF.Max(error, _clusterError[parent]);
            }
        }
        return error;
    }

    private bool TryGetUniformRequestedLod(out int lod)
    {
        lod = -1;
        for (int cluster = 0; cluster < _requestedSelected.Length; cluster++)
        {
            if (!_requestedSelected[cluster] || !_clusterVisible[cluster])
            {
                continue;
            }
            int clusterLod = checked((int)_mesh.Clusters[cluster].LodLevel);
            if (lod < 0)
            {
                lod = clusterLod;
            }
            else if (lod != clusterLod)
            {
                lod = -1;
                return false;
            }
        }
        if (lod < 0)
        {
            lod = DesiredLod;
        }
        return true;
    }

    private int InitializePlanningPageDemand()
    {
        Array.Clear(_pageDemand);
        foreach (var page in PageTable.Pages)
        {
            if (page.IsRootPage)
            {
                _pageDemand[page.PageId] = true;
            }
        }
        for (int cluster = 0; cluster < _clusterSelected.Length; cluster++)
        {
            if (_clusterSelected[cluster])
            {
                _pageDemand[_clusterPage[cluster]] = true;
            }
        }
        int count = 0;
        for (int page = 0; page < _pageDemand.Length; page++)
        {
            count += _pageDemand[page] ? 1 : 0;
        }
        return count;
    }

    private int RefreshGroupPageDemand(RefinementGroup group, int count)
    {
        foreach (uint parent in group.Parents)
        {
            RefreshPageDemand(_clusterPage[parent], ref count);
        }
        foreach (uint child in group.Children)
        {
            RefreshPageDemand(_clusterPage[child], ref count);
        }
        return count;
    }

    private void RefreshPageDemand(uint pageId, ref int count)
    {
        VirtualGeometryPage page = PageTable.Pages[pageId];
        bool demanded = page.IsRootPage;
        for (uint cluster = page.FirstCluster; !demanded && cluster < page.FirstCluster + page.ClusterCount; cluster++)
        {
            demanded = _requestedSelected[cluster] || _clusterSelected[cluster];
        }
        if (demanded != _pageDemand[pageId])
        {
            _pageDemand[pageId] = demanded;
            count += demanded ? 1 : -1;
        }
    }

    private void RebuildUniformSelection(int lod)
    {
        Array.Clear(_clusterSelected);
        SelectedErrorPixels = _error[lod];
        for (int cluster = 0; cluster < _clusterSelected.Length; cluster++)
        {
            _clusterSelected[cluster] = _mesh.Clusters[cluster].LodLevel == (uint)lod;
        }
    }

    private void RebuildSpatialSelection()
    {
        Array.Clear(_groupFrontierResident);
        for (int parentLod = 1; parentLod <= _mesh.MaxLodLevel; parentLod++)
        {
            foreach (int groupIndex in _groupsByParentLod[parentLod])
            {
                if (!_groupRequested[groupIndex])
                {
                    continue;
                }
                bool complete = true;
                foreach (uint child in _refinementGroups[groupIndex].Children)
                {
                    if (_requestedSelected[child])
                    {
                        complete &= (_flags[_clusterPage[child]] & FlagResident) != 0;
                    }
                    else
                    {
                        int descendantGroup = _refinementGroupByParentCluster[child];
                        complete &= descendantGroup >= 0 && _groupFrontierResident[descendantGroup];
                    }
                }
                _groupFrontierResident[groupIndex] = complete;
            }
        }

        Array.Clear(_clusterSelected);
        for (int cluster = 0; cluster < _clusterSelected.Length; cluster++)
        {
            _clusterSelected[cluster] = IsRootCluster(cluster);
        }
        for (int parentLod = _mesh.MaxLodLevel; parentLod > 0; parentLod--)
        {
            foreach (int groupIndex in _groupsByParentLod[parentLod])
            {
                if (!_groupRequested[groupIndex])
                {
                    continue;
                }
                RefinementGroup group = _refinementGroups[groupIndex];
                if (!IsGroupSelected(group, _clusterSelected) || !_groupFrontierResident[groupIndex])
                {
                    continue;
                }
                foreach (uint parent in group.Parents)
                {
                    _clusterSelected[parent] = false;
                }
                foreach (uint child in group.Children)
                {
                    _clusterSelected[child] = true;
                }
            }
        }
        SelectedLod = _mesh.MaxLodLevel;
        SelectedErrorPixels = 0;
        bool hasVisibleCluster = false;
        for (int cluster = 0; cluster < _clusterSelected.Length; cluster++)
        {
            if (_clusterSelected[cluster] && _clusterVisible[cluster])
            {
                hasVisibleCluster = true;
                SelectedLod = Math.Min(SelectedLod, checked((int)_mesh.Clusters[cluster].LodLevel));
                SelectedErrorPixels = MathF.Max(SelectedErrorPixels, _clusterError[cluster]);
            }
        }
        if (!hasVisibleCluster)
        {
            SelectedErrorPixels = 0;
        }
    }

    private sealed record RefinementGroup(uint[] Parents, uint[] Children);
}
