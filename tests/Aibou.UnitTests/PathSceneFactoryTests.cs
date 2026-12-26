using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Memory;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PathSceneFactoryTests
{
    [Fact]
    public void FromSnapshot_ResolvesStockLinearPropertiesAndEmissionByMaterialId()
    {
        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        AssetHandle<AibouMesh> mesh = content.RegisterMesh(CreateMesh());
        AssetHandle<AibouMaterial> material = content.RegisterMaterial(new AibouMaterial
        {
            Vectors = new Dictionary<string, Vector4>(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.2f, 0.4f, 0.6f, 1f),
                [MaterialParameterNames.Emissive] = new Vector4(0.5f, 0.25f, 0.1f, 0f)
            },
            Scalars = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.Metallic] = 0.3f,
                [MaterialParameterNames.Roughness] = 0.7f,
                [MaterialParameterNames.EmissiveStrength] = 2f
            }
        });
        var renderScene = new RenderScene(1);
        renderScene.AddInstance(mesh, material, Matrix4x4.Identity);
        var snapshot = new RaySceneSnapshot();
        snapshot.Extract(renderScene, content);

        PathScene pathScene = PathSceneFactory.FromSnapshot(
            snapshot,
            content,
            ReadOnlySpan<AreaLight>.Empty,
            new Vector3(0.01f, 0.02f, 0.03f));

        PathMaterial converted = pathScene.Material(0);
        Assert.Equal(material.Id, converted.MaterialId);
        Assert.Equal(new Vector3(0.2f, 0.4f, 0.6f), converted.BaseColor);
        Assert.Equal(0.3f, converted.Metallic);
        Assert.Equal(0.7f, converted.Roughness);
        Assert.Equal(new Vector3(1f, 0.5f, 0.2f), converted.Emission);
        Assert.Equal(new Vector3(0.01f, 0.02f, 0.03f), pathScene.Environment);
    }

    [Fact]
    public void FromSnapshot_SamplesTexturesAndRejectsCustomShaders()
    {
        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        AssetHandle<AibouMesh> mesh = content.RegisterMesh(CreateMesh());
        AssetHandle<AibouTexture> texture = content.RegisterTexture(new AibouTexture
        {
            Width = 1,
            Height = 1,
            RgbaPixels = [255, 0, 0, 255],
            GenerateMips = false
        });
        AssetHandle<AibouMaterial> texturedMaterial = content.RegisterMaterial(new AibouMaterial
        {
            Textures = new Dictionary<string, AssetHandle<AibouTexture>>(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.BaseColor] = texture
            }
        });
        var texturedScene = new RenderScene(1);
        texturedScene.AddInstance(mesh, texturedMaterial, Matrix4x4.Identity);
        var texturedSnapshot = new RaySceneSnapshot();
        texturedSnapshot.Extract(texturedScene, content);

        PathScene textured = PathSceneFactory.FromSnapshot(texturedSnapshot, content, ReadOnlySpan<AreaLight>.Empty, Vector3.Zero);
        Assert.Equal(Vector3.UnitX, textured.Resolve(0, new Vector2(0.5f), Vector4.One).BaseColor);

        AssetHandle<AibouMaterial> customMaterial = content.RegisterMaterial(new AibouMaterial
        {
            ShaderTemplate = "Example/Custom"
        });
        var customScene = new RenderScene(1);
        customScene.AddInstance(mesh, customMaterial, Matrix4x4.Identity);
        var customSnapshot = new RaySceneSnapshot();
        customSnapshot.Extract(customScene, content);

        Assert.Throws<NotSupportedException>(() =>
            PathSceneFactory.FromSnapshot(customSnapshot, content, ReadOnlySpan<AreaLight>.Empty, Vector3.Zero));

        // The lenient path used by dynamic lighting keeps the instance and says what it replaced.
        customSnapshot.Extract(customScene, content, null, null, approximate: true);
        List<string> fallbacks = [];
        PathScene lenient = PathSceneFactory.FromSnapshot(
            customSnapshot, content, ReadOnlySpan<AreaLight>.Empty, Vector3.Zero, fallbacks);
        Assert.Equal(1, customSnapshot.ApproximateInstances);
        Assert.NotEqual(0, lenient.Triangles.Length);
        Assert.Contains(fallbacks, message => message.Contains("stock shader", StringComparison.Ordinal));
    }

    [Fact]
    public void FromSnapshot_ConvertsToonAndUnlitModels()
    {
        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        AssetHandle<AibouMesh> mesh = content.RegisterMesh(CreateMesh());
        var color = new Dictionary<string, Vector4>(StringComparer.OrdinalIgnoreCase)
        {
            [MaterialParameterNames.BaseColor] = new Vector4(0.2f, 0.4f, 0.6f, 1f)
        };
        var scene = new RenderScene(2);
        scene.AddInstance(mesh, content.RegisterMaterial(new AibouMaterial { ShaderTemplate = "Aibou/MToon", Vectors = color }), Matrix4x4.Identity);
        scene.AddInstance(mesh, content.RegisterMaterial(new AibouMaterial { ShaderTemplate = "Aibou/Unlit", Vectors = color }), Matrix4x4.Identity);
        var snapshot = new RaySceneSnapshot();
        snapshot.Extract(scene, content);

        PathScene path = PathSceneFactory.FromSnapshot(snapshot, content, [], Vector3.Zero);
        int last = path.Triangles.Length - 1;

        Assert.Equal(PathShadingModel.Toon, path.Material(0).Model);
        PathMaterial unlit = path.Resolve(last, Vector2.Zero, Vector4.One);
        Assert.Equal(Vector3.Zero, unlit.BaseColor);
        Assert.Equal(new Vector3(0.2f, 0.4f, 0.6f), unlit.Emission);
    }

    [Fact]
    public void Create_ConvertsRectangleToOrientedEmissiveTrianglesWithCollisionFreeIds()
    {
        RayTriangle source = CreateRayTriangle(instanceId: 1, primitiveIndex: 0, materialId: 1);
        PathMaterial sourceMaterial = new(1, new Vector3(0.8f), Roughness: 0.5f);
        AreaLight light = AreaLight.CreateRectangle(
            new Vector3(1f, 2f, 3f),
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f),
            widthMeters: 2f,
            heightMeters: 1f,
            range: 10f,
            radianceNits: 12f,
            color: new Vector3(1f, 0.5f, 0.25f));
        light.TwoSided = true;

        PathScene pathScene = PathSceneFactory.Create(
            [source],
            [sourceMaterial],
            [light],
            Vector3.Zero);

        Assert.Equal(3, pathScene.Triangles.Length);
        RayTriangle firstLightTriangle = pathScene.Triangles[1];
        RayTriangle secondLightTriangle = pathScene.Triangles[2];
        Assert.Equal(firstLightTriangle.InstanceId, secondLightTriangle.InstanceId);
        Assert.NotEqual(source.InstanceId, firstLightTriangle.InstanceId);
        Assert.NotEqual(firstLightTriangle.PrimitiveIndex, secondLightTriangle.PrimitiveIndex);
        Assert.True(firstLightTriangle.Surface.TwoSided);
        Assert.True(Vector3.Dot(
            Vector3.Cross(
                firstLightTriangle.B.Position - firstLightTriangle.A.Position,
                firstLightTriangle.C.Position - firstLightTriangle.A.Position),
            firstLightTriangle.A.Normal) > 0f);
        Assert.Equal(firstLightTriangle.Surface.MaterialId, secondLightTriangle.Surface.MaterialId);
        Assert.NotEqual(sourceMaterial.MaterialId, firstLightTriangle.Surface.MaterialId);

        PathMaterial emitter = pathScene.Material(1);
        Vector3 chromaticity = light.ValidateAndGetColor();
        Assert.Equal(chromaticity * light.RadianceNits, emitter.Emission);
        Assert.Equal(Vector3.Zero, emitter.BaseColor);
    }

    private static AibouMesh CreateMesh()
    {
        AibouVertex a = new()
        {
            Position = Vector3.Zero,
            Normal = Vector3.UnitZ,
            Tangent = new Vector4(Vector3.UnitX, 1f),
            Color = Vector4.One
        };
        AibouVertex b = a;
        b.Position = Vector3.UnitX;
        AibouVertex c = a;
        c.Position = Vector3.UnitY;
        return new AibouMesh { Vertices = [a, b, c], Indices = [0u, 1u, 2u] };
    }

    private static RayTriangle CreateRayTriangle(uint instanceId, uint primitiveIndex, uint materialId)
    {
        RayVertex a = new(Vector3.Zero, Vector3.UnitZ, new Vector4(Vector3.UnitX, 1f), Vector2.Zero, Vector4.One);
        RayVertex b = new(Vector3.UnitX, Vector3.UnitZ, new Vector4(Vector3.UnitX, 1f), Vector2.UnitX, Vector4.One);
        RayVertex c = new(Vector3.UnitY, Vector3.UnitZ, new Vector4(Vector3.UnitX, 1f), Vector2.UnitY, Vector4.One);
        return new RayTriangle(instanceId, primitiveIndex, a, b, c, new RaySurface(materialId));
    }
}
