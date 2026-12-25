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
    /// <summary>Gets the parent page by page. For pages with multiple parents, this is the first sorted parent page.</summary>
    public uint[] ParentPageByPage { get; }
    /// <summary>Gets all direct parent pages by page, ordered by page ID.</summary>
    public uint[][] ParentPagesByPage { get; }
    /// <summary>Gets the root page count.</summary>
    public int RootPageCount { get; }

    private VirtualGeometryPageTable(
        VirtualGeometryPage[] pages,
        uint[][] childPagesByPage,
        uint[] parentPageByPage,
        uint[][] parentPagesByPage,
        int rootPageCount)
    {
        Pages = pages;
        ChildPagesByPage = childPagesByPage;
        ParentPageByPage = parentPageByPage;
        ParentPagesByPage = parentPagesByPage;
        RootPageCount = rootPageCount;
    }

    /// <summary>Partitions a virtual-geometry mesh into pages and builds parent/child page dependency tables.</summary>
    public static VirtualGeometryPageTable Build(VirtualGeometryMesh mesh, int clustersPerPage = DefaultClustersPerPage)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clustersPerPage);
        if (mesh.Clusters is null || mesh.Indices is null || mesh.ParentClustersByCluster is null)
        {
            throw new ArgumentException("Mesh cluster, index, and parent-mapping arrays must be initialized.", nameof(mesh));
        }
        if (mesh.MaxLodLevel < 0)
        {
            throw new ArgumentException("The maximum LOD level cannot be negative.", nameof(mesh));
        }

        var clusters = mesh.Clusters;
        if (clusters.Length == 0)
        {
            if (mesh.MaxLodLevel != 0 || mesh.ParentClustersByCluster.Length != 0)
            {
                throw new ArgumentException("An empty mesh cannot declare LOD levels or cluster ancestry.", nameof(mesh));
            }
            return new VirtualGeometryPageTable([], [], [], [], 0);
        }

        if (mesh.ParentClustersByCluster.Length != 0 && mesh.ParentClustersByCluster.Length != clusters.Length)
        {
            throw new ArgumentException("Parent-cluster mappings must be empty or match the cluster count.", nameof(mesh));
        }
        if (mesh.MaxLodLevel > 0 && mesh.ParentClustersByCluster.Length == 0)
        {
            throw new ArgumentException("Multi-level meshes must include direct parent-cluster mappings.", nameof(mesh));
        }

        int observedMaxLod = 0;
        var observedLevels = new bool[mesh.MaxLodLevel + 1];
        uint previousLod = 0;
        for (int c = 0; c < clusters.Length; c++)
        {
            ref readonly var cluster = ref clusters[c];
            if (cluster.LodLevel > (uint)mesh.MaxLodLevel || (c > 0 && cluster.LodLevel < previousLod))
            {
                throw new ArgumentException("Clusters must be ordered by nondecreasing LOD level and match MaxLodLevel.", nameof(mesh));
            }
            if (cluster.TriangleCount == 0 ||
                (ulong)cluster.IndexOffset + (ulong)cluster.TriangleCount * 3UL > (ulong)mesh.Indices.Length)
            {
                throw new ArgumentException($"Cluster {c} has an empty triangle range or an index range outside the mesh.", nameof(mesh));
            }

            observedLevels[cluster.LodLevel] = true;
            observedMaxLod = System.Math.Max(observedMaxLod, checked((int)cluster.LodLevel));
            previousLod = cluster.LodLevel;

            if (mesh.ParentClustersByCluster.Length != 0)
            {
                uint[] parents = mesh.ParentClustersByCluster[c]
                    ?? throw new ArgumentException($"Cluster {c} has a null parent mapping.", nameof(mesh));
                if (cluster.LodLevel == (uint)mesh.MaxLodLevel)
                {
                    if (parents.Length != 0)
                    {
                        throw new ArgumentException($"Root cluster {c} cannot have parent clusters.", nameof(mesh));
                    }
                }
                else if (parents.Length == 0)
                {
                    throw new ArgumentException($"Non-root cluster {c} must have at least one parent cluster.", nameof(mesh));
                }

                var distinctParents = new HashSet<uint>();
                for (int p = 0; p < parents.Length; p++)
                {
                    uint parentIndex = parents[p];
                    if (parentIndex >= (uint)clusters.Length || !distinctParents.Add(parentIndex))
                    {
                        throw new ArgumentException($"Cluster {c} has an invalid or duplicate parent cluster.", nameof(mesh));
                    }
                    if (clusters[parentIndex].LodLevel != cluster.LodLevel + 1)
                    {
                        throw new ArgumentException($"Cluster {c} must map only to clusters on the next coarser LOD.", nameof(mesh));
                    }
                }
            }
        }
        if (observedMaxLod != mesh.MaxLodLevel || observedLevels.Any(level => !level))
        {
            throw new ArgumentException("Mesh LOD levels must be contiguous from zero through MaxLodLevel.", nameof(mesh));
        }

        var pages = new List<VirtualGeometryPage>();
        var clusterToPage = new uint[clusters.Length];
        int clusterIndex = 0;
        int rootCount = 0;
        while (clusterIndex < clusters.Length)
        {
            uint lod = clusters[clusterIndex].LodLevel;
            int start = clusterIndex;
            ulong indexBytes = 0;
            while (clusterIndex < clusters.Length &&
                clusters[clusterIndex].LodLevel == lod &&
                clusterIndex - start < clustersPerPage)
            {
                indexBytes += (ulong)clusters[clusterIndex].TriangleCount * 3UL * sizeof(uint);
                if (indexBytes > uint.MaxValue)
                {
                    throw new ArgumentException("A geometry page exceeds the supported index-byte range.", nameof(mesh));
                }
                clusterIndex++;
            }

            uint pageId = (uint)pages.Count;
            bool isRoot = lod == (uint)mesh.MaxLodLevel;
            if (isRoot)
            {
                rootCount++;
            }
            for (int c = start; c < clusterIndex; c++)
            {
                clusters[c].Reserved = pageId;
                clusterToPage[c] = pageId;
            }

            pages.Add(new VirtualGeometryPage
            {
                PageId = pageId,
                FirstCluster = (uint)start,
                ClusterCount = (uint)(clusterIndex - start),
                LodLevel = lod,
                IsRootPage = isRoot,
                IndexByteCount = (uint)indexBytes
            });
        }

        var childSets = new HashSet<uint>[pages.Count];
        var parentSets = new HashSet<uint>[pages.Count];
        var parentByPage = new uint[pages.Count];
        for (int p = 0; p < pages.Count; p++)
        {
            childSets[p] = [];
            parentSets[p] = [];
            parentByPage[p] = uint.MaxValue;
        }

        if (mesh.ParentClustersByCluster.Length != 0)
        {
            for (int childClusterIndex = 0; childClusterIndex < clusters.Length; childClusterIndex++)
            {
                uint childPage = clusterToPage[childClusterIndex];
                uint[] parentClusters = mesh.ParentClustersByCluster[childClusterIndex];
                for (int parentIndex = 0; parentIndex < parentClusters.Length; parentIndex++)
                {
                    uint parentClusterIndex = parentClusters[parentIndex];
                    uint parentPage = clusterToPage[parentClusterIndex];
                    if (parentPage == childPage)
                    {
                        throw new ArgumentException("Parent and child clusters cannot share a page.", nameof(mesh));
                    }
                    parentSets[childPage].Add(parentPage);
                }
            }
        }

        var childArrays = new uint[pages.Count][];
        var parentArrays = new uint[pages.Count][];
        for (int p = 0; p < pages.Count; p++)
        {
            parentArrays[p] = parentSets[p].Order().ToArray();
            if (parentArrays[p].Length != 0)
            {
                parentByPage[p] = parentArrays[p][0];
                for (int parent = 0; parent < parentArrays[p].Length; parent++)
                {
                    childSets[parentArrays[p][parent]].Add((uint)p);
                }
            }
            childArrays[p] = childSets[p].Order().ToArray();
        }

        return new VirtualGeometryPageTable(pages.ToArray(), childArrays, parentByPage, parentArrays, rootCount);
    }
}
