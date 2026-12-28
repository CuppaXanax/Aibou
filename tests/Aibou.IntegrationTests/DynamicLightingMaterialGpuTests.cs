using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rendering.Authoring;
using Aibou.Rendering.Dynamic;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.Vulkan;
using Xunit;
using Xunit.Abstractions;

namespace Aibou.IntegrationTests;

/// <summary>Verifies that dynamic GPU transport shows authored materials and lights as the CPU path does.</summary>
[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class DynamicLightingMaterialGpuTests(ITestOutputHelper output)
{
    private const int Width = 192;
    private const int Height = 144;
    private const int AccumulatedFrames = 24;

    [Fact]
    public void TypedLayersAndOverridesReachRasterAndPathLighting()
    {
        using var host = PrismGpuFixture.CreateHost("d3d12", Width, Height, options =>
        {
            options.EnableSky = false;
            options.EnableDynamicLighting = true;
            options.AddPathTracing();
        });
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        var scene = renderer.Scene;
        PrismGpuFixture.ConfigureCamera(renderer, Width, Height, 8f);
        var mesh = content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(1, 1));
        byte[] white = [255, 255, 255, 255];
        byte[] blue = [0, 0, 255, 255];
        byte[] flat = [128, 128, 255, 255];
        var p = new WeatheredMetal
        {
            Albedo = new(content, Split(content, white, blue)),
            RustMask = new(content, Split(content, white, white)),
            DetailNormal = new(content, Split(content, flat, flat)),
            Sampler = new(Clamp: true, Point: true),
            Palette = new([new Vector4(1, 0, 0, 1)]),
            Weathering = 0.75f
        };
        using var block = MaterialWriter.Upload(renderer.RHIDevice!, p);
        Assert.Equal(WeatheredMetal.GpuSizeInBytes, block.Bytes.Length);
        Assert.True(WeatheredMetal.WeatheringOffset >= 64);
        VerifyBlock(host, renderer.RHIDevice!, block);

        var parent = Material.Create("Steel", p)
            .Layer(static (parameters, input) => new Surface(parameters.Palette.Data[0]),
                static (parameters, input) => parameters.Weathering)
            .Layer(static (_, _, s) => s with { Emissive = new(s.BaseColor.X, s.BaseColor.Y, s.BaseColor.Z) });
        var child = parent.Derive("Clean", x => x with
        {
            Weathering = 0, Albedo = new(content, Split(content, blue, blue))
        });
        Assert.Equal(0.75f, parent.Parameters.Weathering);
        Assert.Equal(Vector4.One, parent.Parameters.Albedo.Sample(Vector2.One * 0.25f));
        var common = parent.Build(content, 16, 16, doubleSided: true);
        Vector3 left = new(-0.75f, 0, 0), right = new(0.75f, 0, 0);
        uint first = scene.AddInstance(mesh, common, Matrix4x4.CreateTranslation(left));
        uint second = scene.AddInstance(mesh, common, Matrix4x4.CreateTranslation(right));
        Assert.True(block.Bind(scene, first));
        Assert.True(scene.SetMaterial(second, child.Build(content, 16, 16, doubleSided: true)));
        scene.SunLight.Intensity = 0;
        host.RunFrames(4);
        Check(Capture(renderer, host));
        using var lighting = new DynamicLightingRenderer(Width, Height);
        lighting.BindScene(scene, content);
        scene.SetDynamicLighting(0, lighting);
        host.RunFrames(4);
        Check(Capture(renderer, host));
        Assert.Empty(lighting.Fallbacks);
        using var cpu = new DynamicLightingRenderer(Width, Height);
        cpu.BindScene(scene, content);
        cpu.Render(scene.Camera);
        Check(cpu.Pixels.ToArray());

        void Check(Vector3[] pixels)
        {
            var red = Patch(pixels, scene.Camera, left);
            var clean = Patch(pixels, scene.Camera, right);
            Assert.True(red.X > 0.25f && red.X > 3 * red.Z && clean.Z > 0.25f && clean.Z > 3 * clean.X,
                $"Weathered: {red}, clean: {clean}");
        }
    }

    private static void VerifyBlock(IAibouHost host, IRHIDevice device, MaterialWriter block)
    {
        var compiled = MaterialBlockShader.Module.CompileShader(device, host.Services, MaterialBlockShader.Entries.MaterialCS);
        var pipeline = device.CreateComputePipeline(new RHIComputePipelineDesc
        {
            ComputeShaderBytecode = compiled.Bytecode, EntryPoint = "MaterialCS", RootConstant32BitCount = 8
        });
        var target = RHITextureHandle.Invalid;
        try
        {
            target = device.CreateTexture(new RHITextureDesc(1, 1, RHIFormat.R16G16B16A16_Float,
                RHITextureUsage.UnorderedAccess | RHITextureUsage.CopySrc));
            device.BeginFrame();
            try
            {
                var cmd = device.AcquireCommandList();
                cmd.ResourceBarrier([RHIResourceBarrier.Transition(target, RHIResourceState.Common, RHIResourceState.UnorderedAccess)]);
                cmd.SetPipeline(pipeline);
                cmd.SetRootConstants(0, [block.Index, device.GetBindlessUavIndex(target).Index,
                    WeatheredMetal.AlbedoOffset, WeatheredMetal.RustMaskOffset, WeatheredMetal.SamplerOffset,
                    WeatheredMetal.PaletteOffset, WeatheredMetal.WeatheringOffset, 0]);
                cmd.Dispatch(1, 1, 1);
                cmd.ResourceBarrier([RHIResourceBarrier.Transition(target, RHIResourceState.UnorderedAccess, RHIResourceState.Common)]);
                device.Submit(cmd);
            }
            finally
            {
                device.EndFrame();
            }
            Span<Half> pixel = stackalloc Half[4];
            Assert.True(device.TryReadbackRgba16Float(target, pixel, out _, out _));
            Assert.Equal(0.75f, (float)pixel[0]);
            Assert.Equal(0f, (float)pixel[1]);
            Assert.Equal(0.25f, (float)pixel[2]);
        }
        finally
        {
            if (target.IsValid)
            {
                device.DestroyTexture(target);
            }
            device.DestroyPipeline(pipeline);
        }
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void AuthoredMaterialsAndLightsMatchCpuTransport(string backend)
    {
        var (available, detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"{backend} unavailable: {detail}");
        }

        using IAibouHost host = PrismGpuFixture.CreateHost(backend, Width, Height, options =>
        {
            options.EnableSky = false;
            options.EnableDynamicLighting = true;
            options.AddPathTracing();
        });
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        RenderScene scene = renderer.Scene;
        PrismGpuFixture.ConfigureCamera(renderer, Width, Height, 8f);
        uint card = BuildScene(scene, content);

        host.RunFrames(4);
        Vector3[] raster = Capture(renderer, host);
        using var lighting = new DynamicLightingRenderer(Width, Height);
        lighting.BindScene(scene, content);
        scene.SetDynamicLighting(0, lighting);
        host.RunFrames(AccumulatedFrames);
        Vector3[] gpu = Capture(renderer, host);
        Assert.True(lighting.GpuHistoryAvailable);
        Assert.Empty(lighting.Fallbacks);
        Assert.Equal(0, lighting.Diagnostics.UnsupportedInstanceCount);

        using var oracle = new DynamicLightingRenderer(Width, Height);
        oracle.BindScene(scene, content);
        for (int frame = 0; frame < AccumulatedFrames; frame++)
        {
            oracle.Render(scene.Camera);
        }
        Vector3[] cpu = oracle.Pixels.ToArray();

        var patches = new Dictionary<string, Vector3>
        {
            ["textureLeft"] = new(-1.95f, 1.2f, 0.3f), ["textureRight"] = new(-1.65f, 1.2f, 0.3f),
            ["toon"] = new(-0.9f, 1.2f, 0.3f), ["unlitLeft"] = new(-0.15f, 1.2f, 0.3f),
            ["unlitRight"] = new(0.15f, 1.2f, 0.3f), ["normalMapped"] = new(0.9f, 1.2f, 0.3f),
            ["flat"] = new(1.8f, 1.2f, 0.3f), ["cutoutOpen"] = new(-1.4f, -0.8f, 0f),
            ["cutoutShadow"] = new(-1f, -0.8f, 0f), ["blendShadow"] = new(0.4f, -0.8f, 0f),
            ["wall"] = new(-0.3f, -0.8f, 0f), ["cookieDark"] = new(2.04f, -0.8f, 0f), ["cookieLit"] = new(1.36f, -0.8f, 0f)
        };
        var actual = new Dictionary<string, Vector3>();
        foreach ((string name, Vector3 position) in patches)
        {
            Vector3 onGpu = Patch(gpu, scene.Camera, position);
            Vector3 onCpu = Patch(cpu, scene.Camera, position);
            actual.Add(name, onGpu);
            output.WriteLine($"{backend} {name}: gpu={onGpu:F4} cpu={onCpu:F4} raster={Patch(raster, scene.Camera, position):F4}");
        }

        foreach ((string name, Vector3 position) in patches)
        {
            Vector3 expected = Patch(cpu, scene.Camera, position);
            float error = (actual[name] - expected).Length();
            Assert.True(error < expected.Length() * 0.06f + 0.01f, $"{name}: GPU {actual[name]} differs from CPU {expected}.");
        }

        Assert.True(actual["textureLeft"].X > actual["textureLeft"].Z * 4f && actual["textureRight"].Z > actual["textureRight"].X * 4f);
        Assert.True(actual["textureLeft"].Y > 0.05f && actual["textureRight"].Y > 0.05f && actual["toon"].Y < 0.02f,
            "The green light must reach both halves of the first card but not the second card.");
        Assert.True((actual["normalMapped"] - actual["flat"]).Length() > actual["flat"].Length() * 0.1f);
        Assert.InRange(actual["cutoutOpen"].X, actual["wall"].X * 0.95f, actual["wall"].X * 1.05f);
        Assert.True(actual["cutoutShadow"].X < actual["wall"].X * 0.15f);
        Assert.InRange(actual["blendShadow"].X, actual["wall"].X * 0.4f, actual["wall"].X * 0.6f);
        Assert.InRange(actual["cookieDark"].X, actual["wall"].X * 0.95f, actual["wall"].X * 1.05f);
        Vector3 spot = actual["cookieLit"] - actual["wall"];
        Assert.True(spot.X > spot.Z * 1.5f && spot.X > 0.05f, $"The 2500 K spot must look warm, got {spot}.");
        Assert.True(scene.UpdateTransform(card, Matrix4x4.CreateTranslation(-1.8f, 0.45f, 0.3f)));
        Vector3[] moved = Capture(renderer, host);
        Assert.Equal(1, lighting.Diagnostics.GeometryRefits);
        Assert.Equal(1, lighting.Diagnostics.GpuRefits);
        Assert.True(lighting.Diagnostics.GpuHistoryFrames > 1);
        Vector3 red = Patch(moved, scene.Camera, new Vector3(-1.95f, 0.45f, 0.3f));
        Vector3 old = Patch(moved, scene.Camera, patches["textureLeft"]);
        Assert.True(red.X > red.Z * 4f && old.X < old.Z * 2f, $"Moving card: new={red}, vacated={old}");
        scene.ResetMotionHistory();
        host.RunFrames(1);
        Assert.Equal(1u, lighting.Diagnostics.GpuHistoryFrames);
        Assert.True(scene.TeleportInstance(card, Matrix4x4.CreateTranslation(-1.8f, 1.2f, 0.3f)));
        host.RunFrames(1);
        Assert.Equal(0, lighting.Diagnostics.ApproximateInstanceCount);
        Assert.Equal(1u, lighting.Diagnostics.GpuHistoryFrames);
        if (renderer.RHIDevice is VulkanRHIDevice vulkan)
        {
            Assert.Equal(0, vulkan.ValidationErrorCount);
        }
    }

    private static uint BuildScene(RenderScene scene, ContentManager content)
    {
        AssetHandle<AibouMesh> card = content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(0.7f, 0.5f));
        AssetHandle<AibouMesh> caster = content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(0.8f, 0.5f));
        var gray = new Vector4(0.6f, 0.6f, 0.6f, 1f);
        AssetHandle<AibouTexture> split = Split(content, [255, 0, 0, 255], [0, 0, 255, 255]);
        AssetHandle<AibouTexture> warm = Split(content, [255, 128, 32, 255], [32, 128, 255, 255]);

        Add(content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(12f, 12f)), Material(ShaderLibrary.StandardTemplateName, gray), default);
        uint linked = Add(card, Material(ShaderLibrary.StandardTemplateName, new Vector4(1f), texture: warm), new Vector3(-1.8f, 1.2f, 0.3f));
        uint other = Add(card, Material(ShaderLibrary.MToonTemplateName, new Vector4(0.8f, 0f, 0f, 1f)), new Vector3(-0.9f, 1.2f, 0.3f));
        Assert.True(scene.SetLightLinkMask(linked, 1) && scene.SetLightLinkMask(other, 2));
        Add(card, Material(ShaderLibrary.UnlitTemplateName, new Vector4(0.5f, 0.5f, 0.5f, 1f), texture: split), new Vector3(0f, 1.2f, 0.3f));
        Add(card, Material(ShaderLibrary.StandardTemplateName, gray, normal: Split(content, [128, 218, 218, 255], [128, 218, 218, 255])), new Vector3(0.9f, 1.2f, 0.3f));
        Add(card, Material(ShaderLibrary.StandardTemplateName, gray), new Vector3(1.8f, 1.2f, 0.3f));
        Add(caster, Material(ShaderLibrary.StandardTemplateName, new Vector4(1f), alphaCutoff: 0.5f,
            texture: Split(content, [255, 255, 255, 0], [255, 255, 255, 255])), new Vector3(-1.2f, 0.2f, 1f));
        Add(caster, Material(ShaderLibrary.StandardTemplateName, gray with { W = 0.5f }, blend: MaterialBlendMode.AlphaBlend), new Vector3(0.4f, 0.2f, 1f));

        scene.SunLight = new DirectionalLight
        {
            Direction = Vector3.Normalize(new Vector3(0f, -1f, -1f)), Color = Vector3.One, Intensity = 1.5f, CastsShadows = true
        };
        PointLight green = PointLight.Create(new Vector3(-1.8f, 1.2f, 1.2f), 1.6f, Vector3.UnitY, 16f);
        green.LightLinkMask = 1;
        scene.PointLights[0] = green;
        scene.PointLightCount = 1;
        SpotLight spot = SpotLight.Create(new Vector3(1.7f, -0.8f, 1.5f), -Vector3.UnitZ, 4f, 0.3f, 0.35f, Vector3.One, 2f);
        spot.PhotometryMode = LightPhotometryMode.Physical;
        spot.SourceRadiusMeters = 0.03f;
        spot.ColorTemperatureKelvin = 2_500f;
        spot.Cookie = new LightProfile(2, 1, [0f, 1f]);
        scene.SpotLights[0] = spot;
        scene.SpotLightCount = 1;
        return linked;

        uint Add(AssetHandle<AibouMesh> mesh, AssetHandle<AibouMaterial> material, Vector3 position) =>
            scene.AddInstance(mesh, material, Matrix4x4.CreateTranslation(position));

        AssetHandle<AibouMaterial> Material(string template, Vector4 color, float alphaCutoff = 0f,
            MaterialBlendMode blend = MaterialBlendMode.Opaque, AssetHandle<AibouTexture> texture = default, AssetHandle<AibouTexture> normal = default)
        {
            var material = new AibouMaterial
            {
                Name = "DynamicCard",
                ShaderTemplate = template,
                ShadingModel = template == ShaderLibrary.MToonTemplateName ? MaterialShadingModel.MToon
                    : template == ShaderLibrary.UnlitTemplateName ? MaterialShadingModel.Unlit : MaterialShadingModel.PbrMetallicRoughness,
                AlphaCutoff = alphaCutoff,
                BlendMode = blend,
                DoubleSided = true,
                Vectors = { [MaterialParameterNames.BaseColor] = color }
            };
            if (texture.IsValid)
            {
                material.Textures[MaterialParameterNames.BaseColor] = texture;
            }
            if (normal.IsValid)
            {
                material.Textures[MaterialParameterNames.Normal] = normal;
            }
            return content.RegisterMaterial(material);
        }
    }

    private static AssetHandle<AibouTexture> Split(ContentManager content, byte[] left, byte[] right)
    {
        const int size = 16;
        byte[] pixels = new byte[size * size * 4];
        for (int i = 0; i < size * size; i++)
        {
            (i % size < size / 2 ? left : right).CopyTo(pixels, i * 4);
        }
        return content.RegisterTexture(new AibouTexture
        {
            Name = "DynamicSplit", Width = size, Height = size, RgbaPixels = pixels, GenerateMips = false
        });
    }

    private static Vector3[] Capture(RendererSubsystem renderer, IAibouHost host)
    {
        ReadOnlySpan<Half> source = PrismGpuFixture.Capture(renderer, host).Span;
        var pixels = new Vector3[Width * Height];
        for (int i = 0; i < pixels.Length; i++)
        {
            pixels[i] = new Vector3((float)source[i * 4], (float)source[i * 4 + 1], (float)source[i * 4 + 2]);
        }
        return pixels;
    }

    private static Vector3 Patch(Vector3[] pixels, in CameraState camera, Vector3 position)
    {
        Vector4 clip = Vector4.Transform(new Vector4(position, 1f), camera.UnjitteredViewProjectionMatrix);
        int centerX = (int)((clip.X / clip.W * 0.5f + 0.5f) * Width);
        int centerY = (int)((0.5f - clip.Y / clip.W * 0.5f) * Height);
        Vector3 sum = default;
        for (int y = centerY - 2; y <= centerY + 2; y++)
        {
            for (int x = centerX - 2; x <= centerX + 2; x++)
            {
                sum += pixels[y * Width + x];
            }
        }
        return sum / 25f;
    }
}