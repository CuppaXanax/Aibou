using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Sprites;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.World;
using Aibou.World.Components;
using Xunit;

namespace Aibou.IntegrationTests;

/// <summary>Pixel-readback checks for ramp, cutout, sprite atlas, and PS1 mip policies.</summary>
[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class MipChainE2ETests
{
    [Fact]
    public void D3D12_RampHairSpriteAndPs1_PreserveUnfilteredDetail()
    {
        VerifyRampRowsAndDistantHair();
        VerifyScaledSpriteAtlas();
        VerifyDistantPs1Texture();
    }

    private static void VerifyRampRowsAndDistantHair()
    {
        using IAibouHost host = MaterialShaderE2ETests.CreateWarpHost();
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0f, 0f, 1f), Vector3.Zero);
        renderer.Scene.SunLight.Intensity = 3f;
        renderer.Scene.SunLight.CastsShadows = false;
        renderer.Scene.BloomIntensity = 0f;
        renderer.Scene.VignetteStrength = 0f;

        byte[] ilm = new byte[64 * 64 * 4];
        for (int y = 0; y < 64; y++)
        {
            for (int x = 0; x < 64; x++)
            {
                int i = (y * 64 + x) * 4;
                ilm[i + 1] = 128;
                ilm[i + 3] = y < 32 ? (byte)64 : (byte)192;
            }
        }

        byte[] ramp = new byte[64 * 2 * 4];
        for (int y = 0; y < 2; y++)
        {
            for (int x = 0; x < 64; x++)
            {
                int i = (y * 64 + x) * 4;
                ramp[i + (y == 0 ? 0 : 2)] = 255;
                ramp[i + 3] = 255;
            }
        }

        var ilmHandle = content.RegisterTexture(new AibouTexture { Width = 64, Height = 64, RgbaPixels = ilm, IsSrgb = false });
        var rampHandle = content.RegisterTexture(new AibouTexture { Width = 64, Height = 2, RgbaPixels = ramp });
        var rampMaterial = content.RegisterMaterial(new AibouMaterial
        { Name = "TwoRowRamp", ShaderTemplate = ShaderLibrary.MToonTemplateName, ShadingModel = MaterialShadingModel.MToon, Textures = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.Ramp] = rampHandle, [MaterialParameterNames.Ilm] = ilmHandle } });
        uint rampInstance = renderer.Scene.AddInstance(content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(0.8f, 0.8f)),
            rampMaterial, Matrix4x4.Identity);
        host.RunFrames(2);
        byte[] image = MaterialShaderE2ETests.ReadBackbuffer(host, out uint width, out _);
        var redRow = MaterialShaderE2ETests.Pixel(image, width, 64, 59);
        var blueRow = MaterialShaderE2ETests.Pixel(image, width, 64, 69);
        Assert.True(redRow.R > redRow.B + 35 && blueRow.B > blueRow.R + 35,
            $"Adjacent ramp material-ID rows must not average into a seam: {redRow}, {blueRow}.");

        Assert.True(renderer.Scene.RemoveInstance(rampInstance));
        renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0f, 0f, 6f), Vector3.Zero);
        byte[] hair = new byte[64 * 64 * 4];
        for (int y = 0; y < 64; y++)
        {
            for (int x = 0; x < 64; x++)
            {
                int i = (y * 64 + x) * 4;
                hair[i] = 255;
                hair[i + 3] = x % 2 == 0 && y % 2 == 0 ? (byte)255 : (byte)0;
            }
        }

        var hairHandle = content.RegisterTexture(new AibouTexture { Width = 64, Height = 64, RgbaPixels = hair });
        var hairMaterial = content.RegisterMaterial(new AibouMaterial
        { Name = "CutoutHair", ShaderTemplate = ShaderLibrary.UnlitTemplateName, ShadingModel = MaterialShadingModel.Unlit, AlphaCutoff = 0.5f, Textures = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = hairHandle } });
        renderer.Scene.AddInstance(content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(2f, 2f)),
            hairMaterial, Matrix4x4.Identity);
        host.RunFrames(2);
        image = MaterialShaderE2ETests.ReadBackbuffer(host, out width, out _);
        int visible = 0;
        for (int y = 48; y < 80; y++)
        {
            for (int x = 48; x < 80; x++)
            {
                if (MaterialShaderE2ETests.Pixel(image, width, x, y).R > 40)
                {
                    visible++;
                }
            }
        }

        Assert.True(visible > 0, "Alpha-tested hair at six metres must retain visible texels.");
    }

    private static void VerifyScaledSpriteAtlas()
    {
        const uint size = 128;
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12RHI(o =>
            {
                o.InitialWidth = size;
                o.InitialHeight = size;
                o.AdapterPreference = RHIAdapterPreference.Software;
            })
            .AddContentSystem()
            .AddRenderGraph(o =>
            {
                o.Width = size;
                o.Height = size;
                o.ClearColor = Color4.Black;
                o.AddSprites();
            })
            .AddWorld2D().AddWorldRendering().Build();
        host.Start();
        var world = host.Services.GetRequiredService<EntityWorld>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        var device = host.Services.GetRequiredService<IRHIDevice>();
        byte[] atlas = new byte[16 * 8 * 4];
        for (int y = 0; y < 8; y++)
        {
            for (int x = 0; x < 16; x++)
            {
                int i = (y * 16 + x) * 4;
                atlas[i + (x < 8 ? 0 : 1)] = 255;
                atlas[i + 3] = 255;
            }
        }

        SpriteTexture spriteTexture = renderer.GetOrUploadTexture(content.RegisterTexture(
            new AibouTexture { Width = 16, Height = 8, RgbaPixels = atlas }));
        Entity camera = world.Spawn("Camera", Transform2D.Identity);
        camera.Set(Camera2D.CreatePrimary(pixelsPerUnit: 16f));
        Entity sprite = world.Spawn("ScaledAtlasCell", Transform2D.Identity);
        var component = SpriteRenderer2D.Create(spriteTexture, new Vector2(0.5f, 0.5f));
        component.Source = new IntRect(0, 0, 8, 8);
        sprite.Set(component);
        host.Tick(1.0 / 60.0);
        byte[] pixels = new byte[size * size * 4];
        Assert.True(device.TryReadbackTexture2D(device.GetBackBufferTexture(), pixels, out uint width, out _));
        var edge = MaterialShaderE2ETests.Pixel(pixels, width, 67, 64);
        Assert.True(edge.R > edge.G + 100, $"Half-scale atlas cell must remain red next to green cell: {edge}.");
    }

    private static void VerifyDistantPs1Texture()
    {
        using IAibouHost host = MaterialShaderE2ETests.CreateWarpHost(
            configureContent: content => content.RetroTexturePolicy = RetroTexturePolicy.Rgb555NoMips);
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0f, 0f, 30f), Vector3.Zero);
        renderer.Scene.BloomIntensity = 0f;
        renderer.Scene.VignetteStrength = 0f;
        byte[] texels = new byte[64 * 64 * 4];
        for (int y = 0; y < 64; y++)
        {
            for (int x = 0; x < 64; x++)
            {
                int i = (y * 64 + x) * 4;
                texels[i + (((x / 8 + y / 8) & 1) == 0 ? 0 : 2)] = 255;
                texels[i + 3] = 255;
            }
        }

        var texture = new AibouTexture { Width = 64, Height = 64, RgbaPixels = texels };
        var handle = content.RegisterTexture(texture);
        Assert.False(texture.GenerateMips);
        var material = content.RegisterMaterial(new AibouMaterial
        { Name = "Ps1NoMips", ShaderTemplate = ShaderLibrary.UnlitTemplateName, ShadingModel = MaterialShadingModel.Unlit, Textures = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = handle } });
        renderer.Scene.AddInstance(content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(3f, 3f)),
            material, Matrix4x4.Identity);
        host.RunFrames(2);
        byte[] image = MaterialShaderE2ETests.ReadBackbuffer(host, out uint width, out _);
        var pixel = MaterialShaderE2ETests.Pixel(image, width, 63, 63);
        Assert.True(Math.Abs(pixel.R - pixel.B) > 40, $"Distant PS1 texels must not average across mips: {pixel}.");
    }
}
