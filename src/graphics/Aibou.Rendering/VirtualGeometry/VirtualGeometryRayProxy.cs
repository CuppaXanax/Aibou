using System.Runtime.CompilerServices;
using Aibou.Content.Assets;
using Aibou.Content.VirtualGeometry;

namespace Aibou.Rendering.VirtualGeometry;

/// <summary>An ordinary mesh holding the finest uniform-error cut of a virtual mesh that fits a ray-tracing triangle budget.</summary>
internal sealed class VirtualGeometryRayProxy
{
    internal const int StaticTriangleBudget = 1_000_000;
    internal const int DeformingTriangleBudget = 100_000;

    private static readonly ConditionalWeakTable<VirtualGeometryMesh, VirtualGeometryRayProxy> Cache = new();

    private VirtualGeometryRayProxy(AibouMesh mesh, float error, bool isLeafCut)
    {
        Mesh = mesh;
        Error = error;
        IsLeafCut = isLeafCut;
    }

    /// <summary>Gets the compacted mesh, including the morph and skin data of its vertices.</summary>
    internal AibouMesh Mesh { get; }

    /// <summary>Gets the object-space simplification error of the cut.</summary>
    internal float Error { get; }

    /// <summary>Gets whether the cut contains only full-detail clusters.</summary>
    internal bool IsLeafCut { get; }

    internal static VirtualGeometryRayProxy For(VirtualGeometryMesh source)
    {
        if (!Cache.TryGetValue(source, out VirtualGeometryRayProxy? proxy))
        {
            proxy = Create(source, source.IsDeformable ? DeformingTriangleBudget : StaticTriangleBudget);
            Cache.AddOrUpdate(source, proxy);
        }
        return proxy;
    }

    internal static VirtualGeometryRayProxy Create(VirtualGeometryMesh source, int triangleBudget)
    {
        float[] errors = [.. source.Clusters.Select(cluster => cluster.SelfError).Distinct().Order()];
        int low = 0;
        int high = errors.Length - 1;
        while (low < high)
        {
            // Triangle counts never increase with error because each group replaces its children as a unit.
            int middle = (low + high) / 2;
            if (CountTriangles(source, errors[middle]) <= triangleBudget)
            {
                high = middle;
            }
            else
            {
                low = middle + 1;
            }
        }
        float error = errors.Length > 0 ? errors[low] : 0f;

        var remap = new Dictionary<uint, uint>();
        var sources = new List<uint>();
        var indices = new List<uint>();
        bool leaf = true;
        foreach (ref readonly VirtualClusterNode cluster in source.Clusters.AsSpan())
        {
            if (!InCut(in cluster, error))
            {
                continue;
            }
            leaf &= cluster.LodLevel == 0;
            foreach (uint index in source.Indices.AsSpan((int)cluster.IndexOffset, (int)cluster.TriangleCount * 3))
            {
                if (!remap.TryGetValue(index, out uint compact))
                {
                    compact = (uint)sources.Count;
                    remap.Add(index, compact);
                    sources.Add(index);
                }
                indices.Add(compact);
            }
        }

        var mesh = new AibouMesh
        {
            Name = source.Name,
            Vertices = Gather(source.Vertices, sources),
            Indices = [.. indices],
            Bounds = source.Bounds,
            HeadBoneIndex = source.HeadBoneIndex,
            SkinInfluences = source.SkinInfluences,
            SkinInfluenceRanges = Gather(source.SkinInfluenceRanges, sources),
            MorphTargets = [.. source.MorphTargets.Select(target => new AibouMorphTarget
            {
                Name = target.Name,
                PositionDeltas = Gather(target.PositionDeltas, sources),
                NormalDeltas = Gather(target.NormalDeltas, sources)
            })]
        };
        return new VirtualGeometryRayProxy(mesh, error, leaf);
    }

    private static bool InCut(in VirtualClusterNode cluster, float error) =>
        cluster.SelfError <= error && error < cluster.ParentError;

    private static long CountTriangles(VirtualGeometryMesh source, float error)
    {
        long count = 0;
        foreach (ref readonly VirtualClusterNode cluster in source.Clusters.AsSpan())
        {
            if (InCut(in cluster, error))
            {
                count += cluster.TriangleCount;
            }
        }
        return count;
    }

    private static T[] Gather<T>(T[] values, List<uint> indices) where T : struct
    {
        if (values.Length == 0)
        {
            return [];
        }
        var result = new T[indices.Count];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = indices[i] < (uint)values.Length ? values[indices[i]] : default;
        }
        return result;
    }
}
