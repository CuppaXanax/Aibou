using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Deformation;
using Aibou.Core.Memory;
using Aibou.Rendering;
using Aibou.Rendering.Rays;
using Xunit;

namespace Aibou.UnitTests;

public sealed class RaySceneSnapshotTests
{
    [Fact]
    public void Extract_PreservesIdentityAndStockAlphaSurfaceAcrossReuse()
    {
        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        AibouMesh mesh = CreateTriangle();
        AssetHandle<AibouMesh> meshHandle = content.RegisterMesh(mesh);
        AssetHandle<AibouTexture> textureHandle = content.RegisterTexture(new AibouTexture
        {
            Width = 1,
            Height = 1,
            RgbaPixels = [255, 255, 255, 102],
            GenerateMips = false
        });
        AssetHandle<AibouMaterial> materialHandle = content.RegisterMaterial(new AibouMaterial
        {
            DoubleSided = true,
            AlphaCutoff = 0.35f,
            Vectors = new Dictionary<string, Vector4>(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.BaseColor] = new Vector4(1f, 1f, 1f, 0.75f)
            },
            Textures = new Dictionary<string, AssetHandle<AibouTexture>>(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.BaseColor] = textureHandle
            }
        });

        var scene = new RenderScene(2);
        uint instanceId = scene.AddInstance(meshHandle, materialHandle, Matrix4x4.Identity);
        var snapshot = new RaySceneSnapshot();

        snapshot.Extract(scene, content);

        Assert.Equal(1ul, snapshot.Version);
        Assert.Empty(snapshot.UnsupportedInstances.ToArray());
        RayTriangle triangle = Assert.Single(snapshot.Triangles.ToArray());
        Assert.Equal(instanceId, triangle.InstanceId);
        Assert.Equal(0u, triangle.PrimitiveIndex);
        Assert.Equal(materialHandle.Id, triangle.Surface.MaterialId);
        Assert.Equal(0.75f, triangle.Surface.Alpha);
        Assert.Equal(0.35f, triangle.Surface.AlphaCutoff);
        Assert.True(triangle.Surface.TwoSided);
        Assert.NotNull(triangle.Surface.Texture);
        Assert.Equal(102f / 255f, triangle.Surface.Texture!.Sample(Vector2.Zero, 0f), 5);

        snapshot.Extract(scene, content);

        Assert.Equal(2ul, snapshot.Version);
        Assert.Equal(instanceId, Assert.Single(snapshot.Triangles.ToArray()).InstanceId);
    }

    [Fact]
    public void Extract_ReportsCustomShadersAndMissingDeformationInsteadOfUsingFallbackGeometry()
    {
        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        AssetHandle<AibouMesh> mesh = content.RegisterMesh(CreateTriangle());
        AssetHandle<AibouMaterial> customMaterial = content.RegisterMaterial(new AibouMaterial
        {
            ShaderTemplate = "Example/Custom"
        });
        AssetHandle<AibouMaterial> stockMaterial = content.RegisterMaterial(new AibouMaterial());
        var scene = new RenderScene(2);
        uint customInstance = scene.AddInstance(mesh, customMaterial, Matrix4x4.Identity);
        uint deformedInstance = scene.AddInstance(
            mesh,
            stockMaterial,
            Matrix4x4.Identity,
            new DeformationHandle(1));
        var snapshot = new RaySceneSnapshot();

        snapshot.Extract(scene, content);

        Assert.Empty(snapshot.Triangles.ToArray());
        Assert.Collection(
            snapshot.UnsupportedInstances.ToArray(),
            item =>
            {
                Assert.Equal(customInstance, item.InstanceId);
                Assert.Equal(RaySceneUnsupportedReason.CustomShader, item.Reason);
            },
            item =>
            {
                Assert.Equal(deformedInstance, item.InstanceId);
                Assert.Equal(RaySceneUnsupportedReason.MissingDeformation, item.Reason);
            });
    }

    private static AibouMesh CreateTriangle()
    {
        AibouVertex a = new()
        {
            Position = new Vector3(0f, 0f, 0f),
            Normal = Vector3.UnitZ,
            Tangent = new Vector4(Vector3.UnitX, 1f),
            Color = Vector4.One
        };
        AibouVertex b = a;
        b.Position = new Vector3(1f, 0f, 0f);
        AibouVertex c = a;
        c.Position = new Vector3(0f, 1f, 0f);

        return new AibouMesh
        {
            Vertices = [a, b, c],
            Indices = [0u, 1u, 2u]
        };
    }
}
