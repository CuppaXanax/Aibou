using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.VirtualGeometry;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.VirtualGeometry;
using Aibou.RHI;
using Aibou.RHI.Vulkan;
using Xunit;
using Xunit.Abstractions;

namespace Aibou.IntegrationTests;

/// <summary>Verifies that ray hits show the same textures, coverage, blending, and lighting models as raster draws.</summary>
[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class RaySceneMaterialGpuTests(ITestOutputHelper output)
{
    private const int Width = 192;
    private const int Height = 144;

    // The mirrored image of the card that sits above the camera frame.
    private const float MirroredCardRow = 0.855f;

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void ReflectedOffscreenCardKeepsItsMaterial(string backend)
    {
        RequireBackend(backend);
        using var host = PrismGpuFixture.CreateHost(backend, Width, Height, options =>
        {
            options.EnableSky = false;
            options.EnableHybridReflections = true;
            options.AddPathTracing();
            options.HybridReflectionRayQueries = true;
            options.SsrIntensity = 1f;
            options.SsrMaxDistance = 10f;
            options.RtShadowBias = 0.01f;
        });
        host.Start();
        (RendererSubsystem renderer, ContentManager content, AssetHandle<AibouMesh> cardMesh, uint card) = BuildMirrorScene(host);
        RenderScene scene = renderer.Scene;
        host.RunFrames(4);

        Vector3 left = Reflected(renderer, host, -8);
        Vector3 right = Reflected(renderer, host, 8);
        if (!renderer.RHIDevice.Capabilities.SupportsRayTracing)
        {
            Assert.Equal(0, renderer.GetRaySceneDiagnostics().Instances);
            Assert.True(left.Length() + right.Length() < 0.2f, "Without ray queries an off-screen card cannot be reflected.");
            output.WriteLine($"{backend}: ray queries unavailable, screen-space reflections only");
            return;
        }

        output.WriteLine($"{backend}: texture left={left} right={right} scene={renderer.GetRaySceneDiagnostics()}");
        Assert.True(left.Y > left.Z + 0.1f, $"The left half must reflect green texels, got {left}.");
        Assert.True(right.Z > right.Y + 0.1f, $"The right half must reflect blue texels, got {right}.");
        Assert.True(renderer.GetRaySceneDiagnostics().IsExact);

        Vector3 WithMaterial(AssetHandle<AibouMaterial> material)
        {
            Assert.True(scene.SetMaterial(card, material));
            host.RunFrames(4);
            return Reflected(renderer, host, 0);
        }

        // Grazing light separates smooth diffuse falloff from toon bands.
        scene.SunLight.Direction = Vector3.Normalize(new Vector3(-1f, -0.1f, -0.35f));
        var red = new Vector4(1f, 0f, 0f, 1f);
        Vector3 opaque = WithMaterial(Material(content, ShaderLibrary.UnlitTemplateName, red));
        Vector3 cutout = WithMaterial(Material(content, ShaderLibrary.UnlitTemplateName, Vector4.One, alphaCutoff: 0.5f,
            texture: SplitTexture(content, [255, 0, 0, 0], [255, 0, 0, 0])));
        Vector3 blended = WithMaterial(Material(content, ShaderLibrary.UnlitTemplateName, red with { W = 0.5f },
            blend: MaterialBlendMode.AlphaBlend));
        Vector3 pbr = WithMaterial(Material(content, ShaderLibrary.StandardTemplateName, red));
        Vector3 toon = WithMaterial(Material(content, ShaderLibrary.MToonTemplateName, red));
        output.WriteLine($"{backend}: opaque={opaque} cutout={cutout} blended={blended} pbr={pbr} toon={toon}");
        Assert.True(opaque.X > 0.1f);
        Assert.True(cutout.X < opaque.X * 0.05f, "Transparent texels must not appear in reflections.");
        Assert.InRange(blended.X, opaque.X * 0.4f, opaque.X * 0.6f);
        Assert.True(pbr.X > 0.02f && toon.X > 0.02f);
        Assert.True(MathF.Abs(pbr.X - toon.X) > 0.02f && MathF.Abs(pbr.X - opaque.X) > 0.02f,
            "Lighting models must stay distinguishable in reflections.");

        Assert.True(scene.RemoveInstance(card));
        VirtualGeometryMesh dag = ClusterDagBuilder.Build(CreateGrid());
        VirtualGeometryPageTable pages = VirtualGeometryPageTable.Build(dag);
        var pool = new VirtualGeometryPagePool(dag, pages, maxResidentPages: pages.Pages.Length);
        scene.AddVirtualGeometryInstance(dag, pool, Material(content, ShaderLibrary.UnlitTemplateName, red), CardTransform);
        host.RunFrames(4);
        Vector3 virtualCard = Reflected(renderer, host, 0);
        output.WriteLine($"{backend}: virtual={virtualCard} scene={renderer.GetRaySceneDiagnostics()}");
        Assert.InRange(virtualCard.X, opaque.X * 0.9f, opaque.X * 1.1f);
        Assert.Equal(2, renderer.GetRaySceneDiagnostics().Instances);
        AssertNoValidationErrors(renderer);
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void StandaloneReflectionPassShowsTextureTexels(string backend)
    {
        RequireBackend(backend);
        using var host = PrismGpuFixture.CreateHost(backend, Width, Height, options =>
        {
            options.EnableSky = false;
            options.EnableRayTracedReflections = true;
            options.AddPathTracing();
            options.RtReflectionIntensity = 1f;
        });
        host.Start();
        (RendererSubsystem renderer, _, _, uint card) = BuildMirrorScene(host);
        host.RunFrames(4);
        Vector3 left = Reflected(renderer, host, -8);
        Vector3 right = Reflected(renderer, host, 8);
        Assert.True(renderer.Scene.RemoveInstance(card));
        host.RunFrames(4);
        Vector3 empty = Reflected(renderer, host, 0);
        output.WriteLine($"{backend}: left={left} right={right} empty={empty}");
        if (!renderer.RHIDevice.Capabilities.SupportsRayTracing)
        {
            Assert.DoesNotContain(renderer.RenderGraphPasses, pass => pass.Name == "RayTracedReflectionsPass");
            return;
        }

        Assert.True(left.Y > left.Z + 0.03f && right.Z > right.Y + 0.03f, "Each half must reflect its own texels.");
        Assert.True(empty.Y < left.Y * 0.2f && empty.Z < right.Z * 0.2f, "The reflection must leave with the card.");
        AssertNoValidationErrors(renderer);
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void RayTracedShadowFollowsCutoutTexture(string backend)
    {
        RequireBackend(backend);
        using var host = PrismGpuFixture.CreateHost(backend, Width, Height, options =>
        {
            options.EnableSky = false;
            options.EnableRayTracedShadows = true;
            options.AddPathTracing();
            // The ground lies beyond the cascades, so only ray-traced shadows can darken it.
            options.ShadowDistance = 3f;
        });
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        RenderScene scene = renderer.Scene;
        PrismGpuFixture.ConfigureCamera(renderer, Width, Height);
        scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0f, 3.5f, 5.5f), Vector3.Zero);
        scene.SunLight = new DirectionalLight
        {
            Direction = -Vector3.UnitY,
            Intensity = 2.5f,
            Color = Vector3.One,
            CastsShadows = true
        };
        Matrix4x4 flat = Matrix4x4.CreateRotationX(-MathF.PI * 0.5f);
        scene.AddInstance(content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(12f, 12f)),
            Material(content, ShaderLibrary.StandardTemplateName, new Vector4(0.8f, 0.8f, 0.8f, 1f)), flat);
        host.RunFrames(4);
        (double openLeft, double openRight) = ShadowPatches(renderer, host);
        uint occluder = scene.AddInstance(content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(3f, 3f)),
            Material(content, ShaderLibrary.StandardTemplateName, Vector4.One, alphaCutoff: 0.5f,
                texture: SplitTexture(content, [255, 255, 255, 0], [255, 255, 255, 255])),
            flat * Matrix4x4.CreateTranslation(0f, 4.5f, 0f));
        host.RunFrames(4);
        (double left, double right) = ShadowPatches(renderer, host);
        output.WriteLine($"{backend}: open=({openLeft:F4}, {openRight:F4}) cutout=({left:F4}, {right:F4}) scene={renderer.GetRaySceneDiagnostics()}");
        if (!renderer.RHIDevice.Capabilities.SupportsRayTracing)
        {
            Assert.DoesNotContain(renderer.RenderGraphPasses, pass => pass.Name == "RayTracedShadowsPass");
            return;
        }

        Assert.InRange(left, openLeft * 0.98, openLeft * 1.02);
        Assert.True(right < openRight * 0.7, "The opaque half of the texture must cast a shadow.");
        Assert.True(scene.SetMaterial(occluder, Material(content, ShaderLibrary.UnlitTemplateName, Vector4.One)));
        host.RunFrames(4);
        (left, _) = ShadowPatches(renderer, host);
        Assert.True(left < openLeft * 0.7, "An opaque material must shadow the whole footprint.");
        AssertNoValidationErrors(renderer);
    }

    private static readonly Matrix4x4 CardTransform = Matrix4x4.CreateTranslation(0f, 1.5f, -2f);

    private static (RendererSubsystem Renderer, ContentManager Content, AssetHandle<AibouMesh> CardMesh, uint Card) BuildMirrorScene(
        IAibouHost host)
    {
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        RenderScene scene = renderer.Scene;
        PrismGpuFixture.ConfigureCamera(renderer, Width, Height, 4f);
        scene.Camera.Position = new Vector3(0f, 0.8f, 4f);
        scene.SunLight.Direction = Vector3.Normalize(new Vector3(0f, -0.3f, -1f));
        scene.SunLight.Intensity = 3f;
        scene.SunLight.CastsShadows = false;
        AssetHandle<AibouMaterial> mirror = Material(content, ShaderLibrary.StandardTemplateName, new Vector4(0f, 0f, 0f, 1f), roughness: 0.06f);
        AssetHandle<AibouMesh> cardMesh = content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(1.3f, 0.6f));
        scene.AddInstance(content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(12f, 12f)), mirror,
            Matrix4x4.CreateRotationX(-MathF.PI * 0.5f));
        uint card = scene.AddInstance(cardMesh, Material(content, ShaderLibrary.UnlitTemplateName, Vector4.One,
            texture: SplitTexture(content, [0, 255, 0, 255], [0, 0, 255, 255])), CardTransform);
        return (renderer, content, cardMesh, card);
    }

    private static void RequireBackend(string backend)
    {
        var (available, detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"{backend} unavailable: {detail}");
        }
    }

    private static void AssertNoValidationErrors(RendererSubsystem renderer)
    {
        if (renderer.RHIDevice is VulkanRHIDevice vulkan)
        {
            Assert.Equal(0, vulkan.ValidationErrorCount);
        }
    }

    private static AssetHandle<AibouMaterial> Material(
        ContentManager content, string template, Vector4 color, float roughness = 0.8f, float alphaCutoff = 0f,
        MaterialBlendMode blend = MaterialBlendMode.Opaque, AssetHandle<AibouTexture> texture = default)
    {
        var material = new AibouMaterial
        {
            Name = "RayCard",
            ShaderTemplate = template,
            ShadingModel = template == ShaderLibrary.MToonTemplateName ? MaterialShadingModel.MToon
                : template == ShaderLibrary.UnlitTemplateName ? MaterialShadingModel.Unlit
                : MaterialShadingModel.PbrMetallicRoughness,
            AlphaCutoff = alphaCutoff,
            BlendMode = blend,
            DoubleSided = true,
            Scalars = { [MaterialParameterNames.Roughness] = roughness },
            Vectors = { [MaterialParameterNames.BaseColor] = color }
        };
        if (texture.IsValid)
        {
            material.Textures[MaterialParameterNames.BaseColor] = texture;
        }
        return content.RegisterMaterial(material);
    }

    private static AssetHandle<AibouTexture> SplitTexture(ContentManager content, byte[] left, byte[] right)
    {
        const int size = 16;
        byte[] pixels = new byte[size * size * 4];
        for (int i = 0; i < size * size; i++)
        {
            (i % size < size / 2 ? left : right).CopyTo(pixels, i * 4);
        }
        return content.RegisterTexture(new AibouTexture
        {
            Name = "RayCardSplit", Width = size, Height = size, RgbaPixels = pixels, GenerateMips = false
        });
    }

    private static AibouMesh CreateGrid()
    {
        const int n = 10;
        var vertices = new AibouVertex[(n + 1) * (n + 1)];
        var indices = new List<uint>();
        for (int y = 0; y <= n; y++)
        {
            for (int x = 0; x <= n; x++)
            {
                var uv = new Vector2((float)x / n, (float)y / n);
                vertices[y * (n + 1) + x] = new AibouVertex
                {
                    Position = new Vector3((uv.X - 0.5f) * 1.3f, (uv.Y - 0.5f) * 0.6f, 0f),
                    Normal = Vector3.UnitZ, TexCoord = uv, Tangent = new Vector4(1f, 0f, 0f, 1f), Color = Vector4.One
                };
                if (x < n && y < n)
                {
                    uint a = (uint)(y * (n + 1) + x);
                    indices.AddRange([a, a + 1, a + n + 2, a, a + n + 2, a + n + 1]);
                }
            }
        }
        return new AibouMesh
        {
            Name = "RayVirtualCard", Vertices = vertices, Indices = [.. indices],
            Bounds = new BoundingBox(new Vector3(-0.65f, -0.3f, 0f), new Vector3(0.65f, 0.3f, 0f))
        };
    }

    private static Vector3 Reflected(RendererSubsystem renderer, IAibouHost host, int offset) =>
        Mean(PrismGpuFixture.Capture(renderer, host).Span, Width / 2 + offset, (int)(Height * MirroredCardRow), 3);

    private static (double Left, double Right) ShadowPatches(RendererSubsystem renderer, IAibouHost host)
    {
        ReadOnlySpan<Half> pixels = PrismGpuFixture.Capture(renderer, host).Span;
        return (Mean(pixels, Width / 2 - 10, Height / 2, 3).Y, Mean(pixels, Width / 2 + 10, Height / 2, 3).Y);
    }

    private static Vector3 Mean(ReadOnlySpan<Half> pixels, int centerX, int centerY, int radius)
    {
        Vector3 sum = default;
        for (int y = centerY - radius; y <= centerY + radius; y++)
        {
            for (int x = centerX - radius; x <= centerX + radius; x++)
            {
                int i = (y * Width + x) * 4;
                sum += new Vector3((float)pixels[i], (float)pixels[i + 1], (float)pixels[i + 2]);
            }
        }
        return sum / ((radius * 2 + 1) * (radius * 2 + 1));
    }
}
