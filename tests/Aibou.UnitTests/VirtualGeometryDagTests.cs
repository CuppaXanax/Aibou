using System.Runtime.InteropServices;
using Aibou.Content.Importers;
using Aibou.Content.VirtualGeometry;
using Aibou.Rendering.VirtualGeometry;
using Xunit;

namespace Aibou.UnitTests;

public sealed class VirtualGeometryDagTests
{
    [Fact]
    public void VisibilityConstantsRemainFortyWordsForShaderLayout()
    {
        Assert.Equal(40 * sizeof(uint), Marshal.SizeOf<VisBufferConstants>());
    }

    [Fact]
    public async Task ClusterDagBuilder_ProducesMonotonicMultiLevelHierarchyAndValidCuts()
    {
        var importer = new GltfAssetImporter();
        using var ms = new MemoryStream(SampleAssetGenerator.GeneratePbrGltf2Glb());
        var pkg = await importer.ImportModelAsync("sphere.glb", ms);

        var dag = ClusterDagBuilder.Build(pkg.Meshes[0], maxLevels: 4);

        Assert.True(dag.MaxLodLevel >= 1);
        Assert.True(dag.Clusters.Length > 4);

        // Verify strict monotonicity invariant on every cluster: SelfError < ParentError
        for (int i = 0; i < dag.Clusters.Length; i++)
        {
            var c = dag.Clusters[i];
            Assert.True(c.SelfError < c.ParentError, $"Cluster {i} violated monotonic error invariant.");
            Assert.True(c.TriangleCount > 0 && c.TriangleCount <= ClusterDagBuilder.MaxClusterTriangles);
        }

        // Finest cut (threshold = 0) selects all LOD0 leaves; coarse cut selects fewer parent clusters
        int fineCut = ClusterDagBuilder.CountCutClusters(dag, errorThreshold: 0.0f);
        int coarseCut = ClusterDagBuilder.CountCutClusters(dag, errorThreshold: 100.0f);
        Assert.True(fineCut > coarseCut && coarseCut >= 1);
    }
}
