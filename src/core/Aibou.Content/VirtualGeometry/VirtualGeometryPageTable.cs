namespace Aibou.Content.VirtualGeometry;

/// <summary>
/// Partitions a <see cref="VirtualGeometryMesh"/> into root-pinned and streamable geometry pages and tracks parent-child page dependencies for crack-free coarse fallback.
/// </summary>
public sealed class VirtualGeometryPageTable
{
    /// <summary>The constant default clusters per page value.</summary>
    public const int DefaultClustersPerPage = 64;

    /// <summary>Gets the pages.</summary>
    public VirtualGeometryPage[] Pages { get; }
    /// <summary>Gets the child pages by page.</summary>
    public uint[][] ChildPagesByPage { get; }
    /// <summary>Gets the parent page by page.</summary>
    public uint[] ParentPageByPage { get; }
    /// <summary>Gets the root page count.</summary>
    public int RootPageCount { get; }

    private VirtualGeometryPageTable(
        VirtualGeometryPage[] pages,
        uint[][] childPagesByPage,
        uint[] parentPageByPage,
        int rootPageCount)
    {
        Pages = pages;
        ChildPagesByPage = childPagesByPage;
        ParentPageByPage = parentPageByPage;
        RootPageCount = rootPageCount;
    }

    /// <summary>Partitions a virtual-geometry mesh into pages and builds parent/child page dependency tables.</summary>
    public static VirtualGeometryPageTable Build(VirtualGeometryMesh mesh, int clustersPerPage = DefaultClustersPerPage)
    {
        var clusters = mesh.Clusters;
        if (clusters.Length == 0)
        {
            return new VirtualGeometryPageTable([], [], [], 0);
        }

        int maxLod = mesh.MaxLodLevel;
        var pages = new List<VirtualGeometryPage>();
        var clusterToPage = new uint[clusters.Length];

        // Partition clusters per LOD level into contiguous pages so each page has uniform LOD residency
        int i = 0;
        int rootCount = 0;
        while (i < clusters.Length)
        {
            uint lod = clusters[i].LodLevel;
            int start = i;
            uint indexBytes = 0;
            while (i < clusters.Length && clusters[i].LodLevel == lod && (i - start) < clustersPerPage)
            {
                indexBytes += clusters[i].TriangleCount * 3u * sizeof(uint);
                i++;
            }

            uint pageId = (uint)pages.Count;
            bool isRoot = (int)lod == maxLod;
            if (isRoot)
            {
                rootCount++;
            }

            for (int c = start; c < i; c++)
            {
                clusters[c].Reserved = pageId;
                clusterToPage[c] = pageId;
            }

            pages.Add(new VirtualGeometryPage
            {
                PageId = pageId,
                FirstCluster = (uint)start,
                ClusterCount = (uint)(i - start),
                LodLevel = lod,
                IsRootPage = isRoot,
                IndexByteCount = indexBytes
            });
        }

        // Map parent-child page dependencies via GroupId linkage
        var groupToParentPage = new Dictionary<uint, uint>();
        for (int c = 0; c < clusters.Length; c++)
        {
            if (clusters[c].LodLevel > 0 && clusters[c].GroupId != 0)
            {
                groupToParentPage[clusters[c].GroupId] = clusterToPage[c];
            }
        }

        var childSets = new HashSet<uint>[pages.Count];
        var parentByPage = new uint[pages.Count];
        for (int p = 0; p < pages.Count; p++)
        {
            childSets[p] = new HashSet<uint>();
            parentByPage[p] = uint.MaxValue;
        }

        for (int c = 0; c < clusters.Length; c++)
        {
            uint groupId = clusters[c].GroupId;
            if (groupId == 0 || !groupToParentPage.TryGetValue(groupId, out uint parentPage))
            {
                continue;
            }

            uint childPage = clusterToPage[c];
            if (childPage == parentPage)
            {
                continue;
            }

            if (pages[(int)childPage].LodLevel >= pages[(int)parentPage].LodLevel)
            {
                continue;
            }

            childSets[parentPage].Add(childPage);
            if (parentByPage[childPage] == uint.MaxValue)
            {
                parentByPage[childPage] = parentPage;
            }
        }

        var childArrays = new uint[pages.Count][];
        for (int p = 0; p < pages.Count; p++)
        {
            childArrays[p] = childSets[p].ToArray();
        }

        return new VirtualGeometryPageTable(pages.ToArray(), childArrays, parentByPage, rootCount);
    }
}
