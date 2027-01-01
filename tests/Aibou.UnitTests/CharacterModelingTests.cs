using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Modeling;
using Aibou.Modeling.Studio;
using Aibou.Rendering.Anime;
using Aibou.Rendering.Shaders;
using Aibou.RHI.WebGpu;
using Xunit;

namespace Aibou.UnitTests;

public sealed class CharacterModelingTests
{
    [Fact]
    public void PartCache_IsolatesRevisionsAndPreviewAndReturnsUnmodifiedStreams()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, $"model-cache-{Guid.NewGuid():N}");
        try
        {
            static AibouMesh Build() => Forms.Grid(1, 1, (u, v) => new((float)u, (float)v, 0));
            PartCache cache = new(directory);
            AibouMesh first = cache.Part("sheet", "a", Build);
            first.Vertices[0].Position = Vector3.One;
            AibouMesh second = cache.Part("sheet", "a", () => throw new InvalidOperationException());
            Assert.Equal(Vector3.Zero, second.Vertices[0].Position);
            cache.Part("sheet", "b", Build);
            PartCache preview = new(directory, preview: true);
            preview.Part("sheet", "b", Build);
            Assert.Equal(2, cache.Built);
            Assert.Equal(1, cache.Reused);
            Assert.Equal(1, preview.Built);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Carve_IsIndependentOfSchedulingAndHasAClosedEquator()
    {
        Field sphere = Solids.Ellipsoid(default, Vector3.One);
        AibouMesh a = Solids.Carve(sphere, new(-1.2f), new(1.2f), .15, 1);
        AibouMesh b = Solids.Carve(sphere, new(-1.2f), new(1.2f), .15, 2);
        Assert.Equal(a.Indices, b.Indices);
        Assert.Equal(a.Vertices.Select(v => v.Position), b.Vertices.Select(v => v.Position));
        Assert.All(a.Vertices, v => Assert.InRange(Vector3.Dot(v.Normal, v.Position), .999f, 1.001f));
        Vector3[] seam = Assert.Single(Seams.Trace(a, (_, y, _) => y));
        Assert.Equal(seam[0], seam[^1]);
        Assert.All(seam, p => Assert.InRange(Math.Abs(p.Y), 0, .00001f));
    }

    [Fact]
    public void Bind_CombinesDuplicateJointsBeforeTruncatingAndNormalizing()
    {
        Rig rig = new();
        for (int i = 0; i < 5; i++)
        {
            rig.Add($"Bone{i}", Vector3.UnitY * i, i - 1);
        }
        AibouVertex vertex = new();
        rig.Bind(ref vertex, (0, 1), (1, 2), (2, 3), (3, 4), (4, 5), (0, 5));
        Assert.Equal(0u, vertex.BoneIndex0);
        Assert.Equal(2u, vertex.BoneIndex3);
        Assert.Equal(new Vector4(6, 5, 4, 3) / 18, vertex.BoneWeights);
    }

    [Fact]
    public void HeadlessPhoto_ResolvesNearestMeshWithAnimeSurface()
    {
        var catalog = BuiltInMaterialShaderCatalog.Create(new WgslGraphEmitter());
        Assert.True(catalog.RegisterSurface(AnimeSurface.Surface, AnimeSurface.Module).HasSurfaceLighting);
        AibouMesh Quad(float z, Vector4 color)
        {
            AibouMesh mesh = Forms.Grid(1, 1, (u, v) => new((float)u - .5f, (float)v - .5f, z));
            foreach (ref AibouVertex vertex in mesh.Vertices.AsSpan())
            {
                vertex.Color = color;
                vertex.TexCoord1 = new((float)AnimeKind.Face, .8f);
            }
            return mesh;
        }
        PhotoStudio studio = new() { Size = 16, SamplesPerAxis = 1 };
        Photo shot = studio.Shoot(new("front", 0, 0, 2), [Quad(.2f, Vector4.UnitX), Quad(0, Vector4.UnitY)], AnimeSurface.Light);
        Assert.InRange(shot.Pixels[(8 * 16 + 8) * 4], (byte)254, (byte)255);
        Assert.Equal(0, shot.Pixels[(8 * 16 + 8) * 4 + 1]);
    }
}
