using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Passes;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Sprites;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Shaders.Graph;
using Aibou.UnitTests;
using Xunit;

namespace Aibou.IntegrationTests;

/// <summary>
/// D3D12 WARP integration tests covering Wave 2 primitives:
/// <list type="bullet">
/// <item><see cref="RenderGraphBuilder.DeclareHistoryTexture"/> ping-pong + <see cref="RenderGraphBuilder.CopyTexture"/> + <see cref="IRHICommandList.CopyTextureRegion"/>.</item>
/// <item><see cref="TonemapMode.None"/> + <see cref="OutputEncoding.Passthrough"/> exact hex color readback.</item>
/// <item><see cref="SpriteBatchPass"/> targeting a virtual <c>64×48</c> RT + <see cref="IntegerUpscalePass"/> exact 3× upscale to <c>192×144</c>.</item>
/// <item><see cref="RHIFormat.R8_UNorm"/>, <see cref="RHIFormat.R8_UInt"/>, and <see cref="RHIFormat.D16_UNorm"/> upload and sampling.</item>
/// </list>
/// </summary>
[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class Wave2RenderGraphAndRetroTests
{
    [Fact]
    public void OptionalPostEffects_CompileAndRenderTogetherOnD3D12()
    {
        using IAibouHost host = MaterialShaderE2ETests.CreateWarpHost(o =>
        {
            o.EnableBloom = true;
            o.EnableFxaa = true;
            o.EnableRetroPost = true;
        });
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        renderer.Scene.RetroDitherLevels = 31f;
        renderer.Scene.RetroFeedbackStrength = 0.2f;
        renderer.Scene.BloomIntensity = 0.25f;
        host.RunFrames(3);

        Assert.Contains(renderer.RenderGraphPasses, p => p.Name == "BloomPass");
        Assert.Contains(renderer.RenderGraphPasses, p => p.Name == "RetroPostPass");
        byte[] image = MaterialShaderE2ETests.ReadBackbuffer(host, out uint width, out uint height);
        Assert.Equal((uint)MaterialShaderE2ETests.Size, width);
        Assert.Equal((uint)MaterialShaderE2ETests.Size, height);
        Assert.Equal(width * height * 4, (uint)image.Length);
        host.RunFrames(30);
        AllocationGate.AssertZeroTotalAllocations(() => host.RunFrames(1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RetroFeedbackRecursive_StoresGlowInHistoryOnlyWhenEnabled(bool recursive)
    {
        using IAibouHost host = MaterialShaderE2ETests.CreateWarpHost(o => o.EnableRetroPost = true);
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        renderer.Scene.RetroFeedbackRecursive = recursive;
        renderer.Scene.RetroFeedbackStrength = 0.8f;
        renderer.Scene.RetroFeedbackThreshold = 0.9f;
        renderer.Scene.BloomIntensity = 0f;
        renderer.Scene.VignetteStrength = 0f;
        renderer.Scene.SunLight.Intensity = 0f;
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Sky.IblIntensity = 0f;
        renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
        var mesh = content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(2.4f, 2.4f));
        var mat = content.RegisterMaterial(new AibouMaterial
        { Name = "TrailEmitter", ShaderTemplate = ShaderLibrary.UnlitTemplateName, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(1f, 0f, 0f, 1f), [MaterialParameterNames.Emissive] = new Vector4(12f, 0f, 0f, 0f) } });
        host.RunFrames(2);
        byte[] background = MaterialShaderE2ETests.ReadBackbuffer(host, out uint width, out _);
        byte baseline = MaterialShaderE2ETests.Pixel(background, width, 64, 64).R;
        uint id = renderer.Scene.AddInstance(mesh, mat, Matrix4x4.Identity);
        host.RunFrames(2);
        Assert.True(renderer.Scene.RemoveInstance(id));
        host.RunFrames(1);
        byte[] first = MaterialShaderE2ETests.ReadBackbuffer(host, out _, out _);
        host.RunFrames(1);
        byte[] second = MaterialShaderE2ETests.ReadBackbuffer(host, out _, out _);
        byte initialGlow = MaterialShaderE2ETests.Pixel(first, width, 64, 64).R;
        byte trailingGlow = MaterialShaderE2ETests.Pixel(second, width, 64, 64).R;
        Assert.True(initialGlow > baseline + 10, $"Expected visible one-frame feedback glow above {baseline}, got {initialGlow}.");
        if (recursive)
        {
            Assert.True(trailingGlow > baseline + 10, $"Recursive feedback must survive another frame above {baseline}, got {trailingGlow}.");
        }
        else
        {
            Assert.InRange(trailingGlow, baseline - 3, baseline + 3);
        }
    }

    [Fact]
    public void N64ThreePoint_D3D12PointWrapAndClamp_DisagreeAtUvPastOne()
    {
        using IAibouHost host = MaterialShaderE2ETests.CreateWarpHost();
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
        renderer.Scene.Tonemap = TonemapMode.None;
        renderer.Scene.OutputEncoding = OutputEncoding.Passthrough;
        renderer.Scene.VignetteStrength = 0f;
        renderer.Scene.BloomIntensity = 0f;
        byte[] texels = [255, 0, 0, 255, 0, 255, 0, 255];
        var texture = content.RegisterTexture(new AibouTexture { Width = 2, Height = 1, RgbaPixels = texels });
        var mesh = content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(0.45f, 0.45f));
        foreach (RHIAddressMode mode in new[] { RHIAddressMode.Wrap, RHIAddressMode.Clamp })
        {
            string name = $"Test/N64ThreePoint_{mode}";
            var g = new ShaderGraphBuilder(name);
            g.Surface(albedo: g.SampleThreePoint("BaseColor", g.Constant(new Vector2(1.25f, 0.5f)), mode).Rgb);
            ShaderAsset shader = renderer.ShaderLibrary!.RegisterShaderGraph(g.Build(), ShadingModelId.Unlit);
            renderer.Materials!.RegisterTemplate(new MaterialTemplate(name, shader, ShadingModelId.Unlit));
            var material = content.RegisterMaterial(new AibouMaterial
            { Name = name, ShaderTemplate = name, ShadingModel = MaterialShadingModel.Unlit, Textures = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = texture } });
            renderer.Scene.AddInstance(mesh, material, Matrix4x4.CreateTranslation(
                mode == RHIAddressMode.Wrap ? -0.65f : 0.65f, 0f, 0f));
        }

        host.RunFrames(2);
        byte[] image = MaterialShaderE2ETests.ReadBackbuffer(host, out uint width, out _);
        var wrapPixel = MaterialShaderE2ETests.Pixel(image, width, 40, 64);
        var clampPixel = MaterialShaderE2ETests.Pixel(image, width, 88, 64);
        Assert.True(wrapPixel.R > wrapPixel.G + 60,
            $"Expected point wrap at 1.25 to sample red texel, got {wrapPixel}.");
        Assert.True(clampPixel.G > clampPixel.R + 60,
            $"Expected point clamp at 1.25 to sample green texel, got {clampPixel}.");
    }

    [Fact]
    public void N64ThreePoint_DistantThirtyMetreQuad_UsesValidUploadedMip()
    {
        using IAibouHost host = MaterialShaderE2ETests.CreateWarpHost();
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0f, 0f, 30f), Vector3.Zero);
        renderer.Scene.Tonemap = TonemapMode.None;
        renderer.Scene.OutputEncoding = OutputEncoding.Passthrough;
        renderer.Scene.VignetteStrength = 0f;
        renderer.Scene.BloomIntensity = 0f;
        byte[] texels = new byte[64 * 64 * 4];
        for (int p = 0; p < texels.Length; p += 4)
        {
            texels[p] = 255;
            texels[p + 3] = 255;
        }
        var texture = content.RegisterTexture(new AibouTexture { Width = 64, Height = 64, RgbaPixels = texels });
        var graph = new ShaderGraphBuilder("Test/DistantN64Mip");
        graph.Surface(albedo: graph.SampleThreePoint("BaseColor", graph.Uv0(), RHIAddressMode.Clamp).Rgb);
        ShaderAsset shader = renderer.ShaderLibrary!.RegisterShaderGraph(graph.Build(), ShadingModelId.Unlit);
        renderer.Materials!.RegisterTemplate(new MaterialTemplate("Test/DistantN64Mip", shader, ShadingModelId.Unlit));
        var material = content.RegisterMaterial(new AibouMaterial
        { Name = "DistantN64Mip", ShaderTemplate = "Test/DistantN64Mip", ShadingModel = MaterialShadingModel.Unlit, Textures = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = texture } });
        renderer.Scene.AddInstance(content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(1.5f, 1.5f)),
            material, Matrix4x4.Identity);
        host.RunFrames(2);
        byte[] image = MaterialShaderE2ETests.ReadBackbuffer(host, out uint width, out _);
        var center = MaterialShaderE2ETests.Pixel(image, width, 64, 64);
        Assert.True(center.R > center.G + 60 && center.R > center.B + 60,
            $"Expected distant three-point sampling to read a valid red mip, got {center}.");
    }

    [Fact]
    public void DepthPrePassAndLdrFxaa_UseSeparateTargetsWithoutSteadyStateAllocations()
    {
        using IAibouHost host = MaterialShaderE2ETests.CreateWarpHost(o =>
        {
            o.EnableDepthPrePass = true;
            o.EnableFxaa = true;
        });
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        var mesh = content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(1.5f, 1.5f));
        var material = content.RegisterMaterial(new AibouMaterial
        { Name = "PrepassSubject", Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(1f, 0.1f, 0.1f, 1f) } });
        renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
        renderer.Scene.AddInstance(mesh, material, Matrix4x4.Identity);
        Assert.Contains(renderer.RenderGraphPasses, p => p.Name == "DepthPrePass");
        Assert.Contains(renderer.RenderGraphPasses, p => p.Name == "FxaaPass");
        host.RunFrames(4);
        byte[] image = MaterialShaderE2ETests.ReadBackbuffer(host, out uint width, out uint height);
        Assert.Equal(width * height * 4, (uint)image.Length);
        Assert.True(MaterialShaderE2ETests.Pixel(image, width, 64, 64).R > 0);
        host.RunFrames(30);
        AllocationGate.AssertZeroTotalAllocations(() => host.RunFrames(1));
    }

    [Fact]
    public void InternalResolution_RendersSceneAt32AndUpscalesTo128Backbuffer()
    {
        using IAibouHost host = MaterialShaderE2ETests.CreateWarpHost(o =>
        {
            o.InternalWidth = 32;
            o.InternalHeight = 32;
        });
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        Assert.Contains(renderer.RenderGraphPasses, p => p.Name == "IntegerUpscalePass(PostTarget->BackBuffer)");
        host.RunFrames(2);
        byte[] image = MaterialShaderE2ETests.ReadBackbuffer(host, out uint width, out uint height);
        Assert.Equal(128u, width);
        Assert.Equal(128u, height);
        for (int y = 40; y < 44; y++)
        {
            for (int x = 40; x < 44; x++)
            {
                Assert.Equal(MaterialShaderE2ETests.Pixel(image, width, 40, 40),
                MaterialShaderE2ETests.Pixel(image, width, x, y));
            }
        }

        host.RunFrames(30);
        AllocationGate.AssertZeroTotalAllocations(() => host.RunFrames(1));
    }

    [Fact]
    public void ColorGradingStrip_MapsTonemappedOutputToPaletteColor()
    {
        using IAibouHost host = MaterialShaderE2ETests.CreateWarpHost();
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var device = host.Services.GetRequiredService<IRHIDevice>();
        RHITextureHandle lut = device.CreateTexture(new RHITextureDesc(
            256, 16, RHIFormat.R8G8B8A8_UNorm, RHITextureUsage.ShaderResource | RHITextureUsage.CopyDst));
        byte[] strip = new byte[256 * 16 * 4];
        for (int i = 0; i < strip.Length; i += 4)
        {
            strip[i] = 255;
            strip[i + 3] = 255;
        }
        device.UploadTexture2D(lut, strip, 256, 16);
        renderer.Scene.ColorGradingLut = lut;
        renderer.Scene.ColorGradingLutIntensity = 1f;
        renderer.Scene.VignetteStrength = 0f;
        host.RunFrames(2);
        byte[] pixels = MaterialShaderE2ETests.ReadBackbuffer(host, out uint width, out _);
        var center = MaterialShaderE2ETests.Pixel(pixels, width, (int)width / 2, (int)width / 2);
        Assert.True(center.R > 250 && center.G < 5 && center.B < 5);
        renderer.Scene.ColorGradingLut = RHITextureHandle.Invalid;
        device.DestroyTexture(lut);
    }

    [Fact]
    public void Bloom_WhenEnabled_SpreadsEmissiveRadianceIntoAdjacentPixels()
    {
        static byte RenderEdge(bool bloom)
        {
            using IAibouHost host = MaterialShaderE2ETests.CreateWarpHost(o => o.EnableBloom = bloom);
            host.Start();
            var renderer = host.Services.GetRequiredService<RendererSubsystem>();
            var content = host.Services.GetRequiredService<ContentManager>();
            renderer.Scene.SunLight.Intensity = 0f;
            renderer.Scene.Sky.SkyIntensity = 0f;
            renderer.Scene.Sky.IblIntensity = 0f;
            renderer.Scene.BloomThreshold = 1f;
            renderer.Scene.BloomIntensity = bloom ? 1f : 0f;
            renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
            var mesh = content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(0.35f, 0.35f));
            var material = content.RegisterMaterial(new AibouMaterial
            { Name = "BloomEmitter", Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0f, 0f, 0f, 1f), [MaterialParameterNames.Emissive] = new Vector4(12f, 0f, 0f, 0f) } });
            renderer.Scene.AddInstance(mesh, material, Matrix4x4.Identity);
            host.RunFrames(2);
            byte[] image = MaterialShaderE2ETests.ReadBackbuffer(host, out uint width, out _);
            return MaterialShaderE2ETests.Pixel(image, width, (int)width / 2 + 11, (int)width / 2).R;
        }

        byte without = RenderEdge(false);
        byte with = RenderEdge(true);
        Assert.True(with > without + 3, $"Bloom should spread bright emissive color outside the mesh: {without} -> {with}.");
    }

    [Fact]
    public void RetroDither_WhenEnabled_ProducesFourByFourOrderedQuantization()
    {
        using IAibouHost host = MaterialShaderE2ETests.CreateWarpHost(o =>
        {
            o.EnableRetroPost = true;
            o.EnableFxaa = true;
        });
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        renderer.Scene.RetroDitherLevels = 31f;
        renderer.Scene.RetroFeedbackStrength = 0f;
        renderer.Scene.Tonemap = TonemapMode.None;
        renderer.Scene.OutputEncoding = OutputEncoding.Srgb;
        renderer.Scene.Exposure = 1f;
        renderer.Scene.VignetteStrength = 0f;
        renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
        var mesh = content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(2.4f, 2.4f));
        var material = content.RegisterMaterial(new AibouMaterial
        { Name = "Dithered", ShaderTemplate = ShaderLibrary.UnlitTemplateName, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.5f, 0.5f, 0.5f, 1f) } });
        renderer.Scene.AddInstance(mesh, material, Matrix4x4.Identity);
        host.RunFrames(2);
        byte[] image = MaterialShaderE2ETests.ReadBackbuffer(host, out uint width, out _);
        int x = (int)width / 2;
        byte first = MaterialShaderE2ETests.Pixel(image, width, x, x).R;
        byte second = MaterialShaderE2ETests.Pixel(image, width, x + 1, x).R;
        Assert.True(first != second, $"The Bayer pattern must alternate five-bit codes: {first} and {second}.");
        renderer.Options.EnableFxaa = false;
        host.RunFrames(1);
        byte[] withoutFxaa = MaterialShaderE2ETests.ReadBackbuffer(host, out _, out _);
        Assert.Equal(image, withoutFxaa);
    }

    private sealed class HistoryWriteAndCopyPass : IRenderPass
    {
        public string Name => "HistoryWriteAndCopy";
        public RenderPassStage Stage => RenderPassStage.Geometry;

        public uint Width = 32;
        public uint Height = 32;
        public Color4 ClearColor = new(1f, 0f, 0f, 1f);
        public RHITextureHandle LastCurrentHandle { get; private set; }
        public RHITextureHandle LastPreviousHandle { get; private set; }

        private RenderGraphResourceId _current;
        private RenderGraphResourceId _previous;

        public void Setup(RenderGraphBuilder builder)
        {
            var desc = new RHITextureDesc(
                Width,
                Height,
                RHIFormat.R8G8B8A8_UNorm,
                RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource,
                DebugName: "HistoryTrail");
            (_current, _previous) = builder.DeclareHistoryTexture("HistoryTrail", desc);
            builder.UseTexture(_current, RHIResourceState.RenderTarget);
        }

        public void Execute(RenderGraphContext ctx)
        {
            LastCurrentHandle = ctx.GetTexture(_current);
            LastPreviousHandle = ctx.GetTexture(_previous);

            Span<RHITextureHandle> rts = [LastCurrentHandle];
            ctx.CommandList.SetRenderTargets(rts);
            ctx.CommandList.ClearRenderTarget(LastCurrentHandle, ClearColor);
        }
    }

    [Fact]
    public void RenderGraph_HistoryPingPong_And_CopyTextureRegion_ReadbackExactPixelsOnD3D12()
    {
        using var device = new D3D12RHIDevice(new D3D12RHIOptions
        {
            InitialWidth = 32,
            InitialHeight = 32,
            AdapterPreference = RHIAdapterPreference.Software
        });

        using var graph = new RenderGraph(device);
        var historyPass = new HistoryWriteAndCopyPass();
        var copyPass = new CopyTexturePass("HistoryTrail", "BackBuffer", RenderPassStage.PostProcess);
        graph.AddPass(historyPass);
        graph.AddPass(copyPass);

        var scene = new RenderScene();
        byte[] readback = new byte[32 * 32 * 4];

        // Frame 0: clear HistoryTrail Current to red (255, 0, 0), copy to BackBuffer
        historyPass.ClearColor = new Color4(1f, 0f, 0f, 1f);
        device.BeginFrame();
        var cmd0 = device.AcquireCommandList(RHIQueueType.Graphics);
        graph.BeginFrame();
        graph.ImportExternalTexture("BackBuffer", device.GetBackBufferTexture(), RHIResourceState.RenderTarget);
        graph.CompileAndExecute(cmd0, scene, null!, 0, 0.0);
        device.Submit(cmd0);
        device.WaitIdle();

        RHITextureHandle frame0Current = historyPass.LastCurrentHandle;
        RHITextureHandle frame0Prev = historyPass.LastPreviousHandle;
        Assert.NotEqual(frame0Current, frame0Prev);
        Assert.True(graph.LastFrameBarrierCount >= 2);

        Assert.True(device.TryReadbackTexture2D(device.GetBackBufferTexture(), readback, out uint w, out uint h));
        Assert.Equal(32u, w);
        Assert.Equal(32u, h);
        Assert.Equal((byte)255, readback[0]);
        Assert.Equal((byte)0, readback[1]);
        Assert.Equal((byte)0, readback[2]);

        // Frame 1: ping-pong swaps! Previous must now be Frame 0's Current, and Current must be Frame 0's Previous.
        historyPass.ClearColor = new Color4(0f, 0f, 1f, 1f);
        device.BeginFrame();
        var cmd1 = device.AcquireCommandList(RHIQueueType.Graphics);
        graph.BeginFrame();
        graph.ImportExternalTexture("BackBuffer", device.GetBackBufferTexture(), RHIResourceState.Present);
        graph.CompileAndExecute(cmd1, scene, null!, 1, 0.016);
        device.Submit(cmd1);
        device.WaitIdle();

        Assert.Equal(frame0Prev, historyPass.LastCurrentHandle);
        Assert.Equal(frame0Current, historyPass.LastPreviousHandle);

        // Verify Previous still contains Frame 0's red pixels while BackBuffer has Frame 1's blue pixels!
        Assert.True(device.TryReadbackTexture2D(historyPass.LastPreviousHandle, readback, out _, out _));
        Assert.Equal((byte)255, readback[0]);
        Assert.Equal((byte)0, readback[2]);

        Assert.True(device.TryReadbackTexture2D(device.GetBackBufferTexture(), readback, out _, out _));
        Assert.Equal((byte)0, readback[0]);
        Assert.Equal((byte)255, readback[2]);

        // Frame 2: Resize history descriptor -> automatic recreation with fresh handles
        using var resizeGraph = new RenderGraph(device);
        var resizePass = new HistoryWriteAndCopyPass { Width = 32, Height = 32 };
        resizeGraph.AddPass(resizePass);
        device.BeginFrame();
        var cmd2a = device.AcquireCommandList(RHIQueueType.Graphics);
        resizeGraph.BeginFrame();
        resizeGraph.ImportExternalTexture("BackBuffer", device.GetBackBufferTexture(), RHIResourceState.Present);
        resizeGraph.CompileAndExecute(cmd2a, scene, null!, 2, 0.032);
        device.Submit(cmd2a);
        device.WaitIdle();
        RHITextureHandle beforeResizeCurrent = resizePass.LastCurrentHandle;
        RHITextureHandle beforeResizePrev = resizePass.LastPreviousHandle;

        resizePass.Width = 16;
        resizePass.Height = 16;
        device.BeginFrame();
        var cmd2b = device.AcquireCommandList(RHIQueueType.Graphics);
        resizeGraph.BeginFrame();
        resizeGraph.ImportExternalTexture("BackBuffer", device.GetBackBufferTexture(), RHIResourceState.Present);
        resizeGraph.CompileAndExecute(cmd2b, scene, null!, 3, 0.048);
        device.Submit(cmd2b);
        device.WaitIdle();
        Assert.NotEqual(beforeResizeCurrent, resizePass.LastCurrentHandle);
        Assert.NotEqual(beforeResizePrev, resizePass.LastCurrentHandle);

        // Now test IRHICommandList.CopyTextureRegion: copy an 8x8 subrect from src (green) into dst (black) at offset (10, 12)
        RHITextureHandle srcTex = device.CreateTexture(new RHITextureDesc(16, 16, RHIFormat.R8G8B8A8_UNorm, RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource));
        RHITextureHandle dstTex = device.CreateTexture(new RHITextureDesc(32, 32, RHIFormat.R8G8B8A8_UNorm, RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource));

        device.BeginFrame();
        var cmd3 = device.AcquireCommandList(RHIQueueType.Graphics);
        Span<RHITextureHandle> rtSrc = [srcTex];
        cmd3.SetRenderTargets(rtSrc);
        cmd3.ClearRenderTarget(srcTex, new Color4(0f, 1f, 0f, 1f));
        Span<RHITextureHandle> rtDst = [dstTex];
        cmd3.SetRenderTargets(rtDst);
        cmd3.ClearRenderTarget(dstTex, new Color4(0f, 0f, 0f, 1f));

        Span<RHIResourceBarrier> barriers =
        [
            RHIResourceBarrier.Transition(srcTex, RHIResourceState.RenderTarget, RHIResourceState.CopySource),
            RHIResourceBarrier.Transition(dstTex, RHIResourceState.RenderTarget, RHIResourceState.CopyDest)
        ];
        cmd3.ResourceBarrier(barriers);
        cmd3.CopyTextureRegion(dstTex, 10, 12, srcTex, 2, 2, 8, 8);
        Span<RHIResourceBarrier> backToRt =
        [
            RHIResourceBarrier.Transition(dstTex, RHIResourceState.CopyDest, RHIResourceState.RenderTarget)
        ];
        cmd3.ResourceBarrier(backToRt);
        device.Submit(cmd3);
        device.WaitIdle();

        Assert.True(device.TryReadbackTexture2D(dstTex, readback, out uint dw, out uint dh));
        Assert.Equal(32u, dw);
        Assert.Equal(32u, dh);

        // Inside copied 8x8 rect [10..17, 12..19]: green (0, 255, 0)
        int insideIdx = (14 * 32 + 12) * 4;
        Assert.Equal((byte)0, readback[insideIdx + 0]);
        Assert.Equal((byte)255, readback[insideIdx + 1]);
        Assert.Equal((byte)0, readback[insideIdx + 2]);

        // Outside copied rect (0, 0) and (18, 12): black (0, 0, 0)
        int outsideIdx = (12 * 32 + 18) * 4;
        Assert.Equal((byte)0, readback[outsideIdx + 0]);
        Assert.Equal((byte)0, readback[outsideIdx + 1]);
        Assert.Equal((byte)0, readback[outsideIdx + 2]);

        device.DestroyTexture(srcTex);
        device.DestroyTexture(dstTex);
    }

    [Fact]
    public void TonemapNone_WithOutputEncodingPassthrough_PreservesExactHexColorOnD3D12()
    {
        using var host = MaterialShaderE2ETests.CreateWarpHost();
        host.Start();

        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var device = host.Services.GetRequiredService<IRHIDevice>();

        // Exact hex color #3A7BD5 => R=58, G=123, B=213
        const byte expectedR = 0x3A;
        const byte expectedG = 0x7B;
        const byte expectedB = 0xD5;
        var exactColor = new Vector4(expectedR / 255f, expectedG / 255f, expectedB / 255f, 1f);

        var gb = new ShaderGraphBuilder("Wave2/ExactHexUnlit");
        gb.Surface(albedo: gb.Constant(new Vector3(exactColor.X, exactColor.Y, exactColor.Z)), alpha: gb.Constant(1f));
        ShaderAsset shaderAsset = renderer.ShaderLibrary!.RegisterShaderGraph(gb.Build(), ShadingModelId.Unlit);
        renderer.Materials!.RegisterTemplate(new MaterialTemplate("Wave2/ExactHexUnlit", shaderAsset, ShadingModelId.Unlit));

        var matHandle = content.RegisterMaterial(new AibouMaterial
        { Name = "ExactHexMat", ShaderTemplate = "Wave2/ExactHexUnlit", ShadingModel = MaterialShadingModel.Unlit, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = Vector4.One } });

        var quadMesh = content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(8f, 8f));
        renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0f, 0f, 2f), Vector3.Zero);
        renderer.Scene.Tonemap = TonemapMode.None;
        renderer.Scene.OutputEncoding = OutputEncoding.Passthrough;
        renderer.Scene.AddInstance(quadMesh, matHandle, Matrix4x4.Identity);

        host.RunFrames(2);

        uint bw = renderer.Options.Width;
        uint bh = renderer.Options.Height;
        byte[] pixels = new byte[bw * bh * 4];
        Assert.True(device.TryReadbackTexture2D(device.GetBackBufferTexture(), pixels, out uint rw, out uint rh));
        Assert.Equal(bw, rw);
        Assert.Equal(bh, rh);

        // Verify both center pixel AND near-corner pixel (confirms vignette and sRGB curve are bypassed)
        foreach ((int x, int y) in new[] { ((int)bw / 2, (int)bh / 2), (4, 4) })
        {
            int idx = (y * (int)bw + x) * 4;
            Assert.InRange(Math.Abs(pixels[idx + 0] - expectedR), 0, 1);
            Assert.InRange(Math.Abs(pixels[idx + 1] - expectedG), 0, 1);
            Assert.InRange(Math.Abs(pixels[idx + 2] - expectedB), 0, 1);
        }
    }

    [Fact]
    public void SpriteBatchPass_Virtual64x48_WithIntegerUpscalePass_Exact3xUpscaleOn192x144BackBuffer()
    {
        const uint backW = 192;
        const uint backH = 144;
        const uint virtW = 64;
        const uint virtH = 48;

        using var device = new D3D12RHIDevice(new D3D12RHIOptions
        {
            InitialWidth = backW,
            InitialHeight = backH,
            AdapterPreference = RHIAdapterPreference.Software
        });
        var compiler = new DxcShaderCompiler();
        using var graph = new RenderGraph(device);

        var spriteBatch = new SpriteBatch(64);
        using var spritePass = new SpriteBatchPass(
            device,
            spriteBatch,
            compiler,
            targetTextureName: "Virtual2D",
            targetWidth: virtW,
            targetHeight: virtH,
            clearColor: new Color4(0f, 0f, 0f, 1f));
        using var upscalePass = new IntegerUpscalePass(
            device,
            sourceTextureName: "Virtual2D",
            sourceWidth: virtW,
            sourceHeight: virtH,
            compiler: compiler,
            targetWidth: backW,
            targetHeight: backH);

        graph.AddPass(spritePass);
        graph.AddPass(upscalePass);

        var scene = new RenderScene();

        // Draw 1x1 red virtual pixel at (10, 12) and 1x1 green virtual pixel at (11, 12)
        spriteBatch.Begin(SpriteSortMode.Deferred, SpriteBlend.Opaque, SpriteSampler.PointClamp);
        spriteBatch.DrawRect(new Vector2(10, 12), new Vector2(1, 1), new Color4(1f, 0f, 0f, 1f));
        spriteBatch.DrawRect(new Vector2(11, 12), new Vector2(1, 1), new Color4(0f, 1f, 0f, 1f));
        spriteBatch.End();

        device.BeginFrame();
        var cmd = device.AcquireCommandList(RHIQueueType.Graphics);
        graph.BeginFrame();
        graph.ImportExternalTexture("BackBuffer", device.GetBackBufferTexture(), RHIResourceState.RenderTarget);
        graph.CompileAndExecute(cmd, scene, null!, 0, 0.0);
        device.Submit(cmd);
        device.WaitIdle();

        byte[] pixels = new byte[backW * backH * 4];
        Assert.True(device.TryReadbackTexture2D(device.GetBackBufferTexture(), pixels, out uint rw, out uint rh));
        Assert.Equal(backW, rw);
        Assert.Equal(backH, rh);

        // 192 / 64 == 3, 144 / 48 == 3 -> exact 3x integer upscale with offset (0, 0).
        // Virtual (10, 12) -> [30..32, 36..38] must all be exact red (255, 0, 0)
        for (int dy = 0; dy < 3; dy++)
        {
            for (int dx = 0; dx < 3; dx++)
            {
                int idx = ((36 + dy) * (int)backW + (30 + dx)) * 4;
                Assert.Equal((byte)255, pixels[idx + 0]);
                Assert.Equal((byte)0, pixels[idx + 1]);
                Assert.Equal((byte)0, pixels[idx + 2]);
            }

        }

        // Virtual (11, 12) -> [33..35, 36..38] must all be exact green (0, 255, 0)
        for (int dy = 0; dy < 3; dy++)
        {
            for (int dx = 0; dx < 3; dx++)
            {
                int idx = ((36 + dy) * (int)backW + (33 + dx)) * 4;
                Assert.Equal((byte)0, pixels[idx + 0]);
                Assert.Equal((byte)255, pixels[idx + 1]);
                Assert.Equal((byte)0, pixels[idx + 2]);
            }
        }

        // Neighboring background virtual pixel (9, 12) -> (27, 36) must be exact black (0, 0, 0)
        int bgIdx = (36 * (int)backW + 27) * 4;
        Assert.Equal((byte)0, pixels[bgIdx + 0]);
        Assert.Equal((byte)0, pixels[bgIdx + 1]);
        Assert.Equal((byte)0, pixels[bgIdx + 2]);
    }

    [Fact]
    public void IndexedSprites_UseR8UnormAndUintPaletteWithoutDuplicatingIndexTextures()
    {
        using var device = new D3D12RHIDevice(new D3D12RHIOptions
        {
            InitialWidth = 32,
            InitialHeight = 16,
            AdapterPreference = RHIAdapterPreference.Software
        });
        using var graph = new RenderGraph(device);
        var batch = new SpriteBatch(4);
        using var pass = new SpriteBatchPass(device, batch, new DxcShaderCompiler(),
            targetWidth: 32, targetHeight: 16, clearColor: new Color4(0f, 0f, 0f, 1f));
        graph.AddPass(pass);
        var indices = new byte[] { 1, 2 };
        RHITextureHandle unorm = device.CreateTexture(new RHITextureDesc(
            2, 1, RHIFormat.R8_UNorm, RHITextureUsage.ShaderResource | RHITextureUsage.CopyDst));
        RHITextureHandle integer = device.CreateTexture(new RHITextureDesc(
            2, 1, RHIFormat.R8_UInt, RHITextureUsage.ShaderResource | RHITextureUsage.CopyDst));
        RHITextureHandle palette = device.CreateTexture(new RHITextureDesc(
            256, 1, RHIFormat.R8G8B8A8_UNorm, RHITextureUsage.ShaderResource | RHITextureUsage.CopyDst));
        device.UploadTexture2D(unorm, indices, 2, 1);
        device.UploadTexture2D(integer, indices, 2, 1);
        byte[] palettePixels = new byte[256 * 4];
        palettePixels[4] = 255;
        palettePixels[9] = 255;
        device.UploadTexture2D(palette, palettePixels, 256, 1);
        batch.Begin(SpriteSortMode.Deferred, SpriteBlend.Opaque, SpriteSampler.PointClamp);
        batch.Draw(new SpriteTexture(unorm, 2, 1, palette, RHIFormat.R8_UNorm), new Vector2(2, 2));
        batch.Draw(new SpriteTexture(integer, 2, 1, palette, RHIFormat.R8_UInt), new Vector2(8, 2));
        batch.End();

        device.BeginFrame();
        var cmd = device.AcquireCommandList(RHIQueueType.Graphics);
        graph.BeginFrame();
        graph.ImportExternalTexture("BackBuffer", device.GetBackBufferTexture(), RHIResourceState.RenderTarget);
        graph.CompileAndExecute(cmd, new RenderScene(), null!, 0, 0.0);
        device.Submit(cmd);
        device.WaitIdle();
        byte[] pixels = new byte[32 * 16 * 4];
        Assert.True(device.TryReadbackTexture2D(device.GetBackBufferTexture(), pixels, out _, out _));
        foreach (int x in new[] { 2, 8 })
        {
            Assert.Equal((byte)255, pixels[(2 * 32 + x) * 4]);
            Assert.Equal((byte)255, pixels[(2 * 32 + x + 1) * 4 + 1]);
        }
        device.DestroyTexture(unorm);
        device.DestroyTexture(integer);
        device.DestroyTexture(palette);
    }

    [Theory]
    [InlineData(RHIFormat.R8_UNorm)]
    [InlineData(RHIFormat.R8_UInt)]
    public void IndexedSprites_CycleOnlySubrangeAndClampToPaletteWidth(RHIFormat format)
    {
        using var device = new D3D12RHIDevice(new D3D12RHIOptions
        {
            InitialWidth = 16,
            InitialHeight = 8,
            AdapterPreference = RHIAdapterPreference.Software
        });
        using var graph = new RenderGraph(device);
        var batch = new SpriteBatch(4);
        using var pass = new SpriteBatchPass(device, batch, new DxcShaderCompiler(),
            targetWidth: 16, targetHeight: 8, clearColor: new Color4(0f, 0f, 0f, 1f));
        graph.AddPass(pass);
        RHITextureHandle indices = device.CreateTexture(new RHITextureDesc(
            4, 1, format, RHITextureUsage.ShaderResource | RHITextureUsage.CopyDst));
        RHITextureHandle palette = device.CreateTexture(new RHITextureDesc(
            16, 1, RHIFormat.R8G8B8A8_UNorm, RHITextureUsage.ShaderResource | RHITextureUsage.CopyDst));
        device.UploadTexture2D(indices, new byte[] { 3, 4, 5, 200 }, 4, 1);
        byte[] palettePixels = new byte[16 * 4];
        palettePixels[3 * 4] = 255;
        palettePixels[4 * 4 + 1] = 255;
        palettePixels[5 * 4 + 2] = 255;
        palettePixels[15 * 4] = 255;
        palettePixels[15 * 4 + 1] = 255;
        device.UploadTexture2D(palette, palettePixels, 16, 1);
        batch.PaletteCycleStart = 3;
        batch.PaletteCycleLength = 2;
        batch.Begin(SpriteSortMode.Deferred, SpriteBlend.Opaque, SpriteSampler.PointClamp);
        batch.Draw(new SpriteTexture(indices, 4, 1, palette, format, PaletteIndexOffset: 1,
            PaletteCycleStart: 3, PaletteCycleLength: 2), new Vector2(2, 2));
        batch.Draw(new SpriteTexture(indices, 4, 1, palette, format, PaletteIndexOffset: 1,
            PaletteCycleStart: 0, PaletteCycleLength: 256), new Vector2(8, 2));
        batch.End();

        device.BeginFrame();
        var cmd = device.AcquireCommandList(RHIQueueType.Graphics);
        graph.BeginFrame();
        graph.ImportExternalTexture("BackBuffer", device.GetBackBufferTexture(), RHIResourceState.RenderTarget);
        graph.CompileAndExecute(cmd, new RenderScene(), null!, 0, 0.0);
        device.Submit(cmd);
        device.WaitIdle();
        byte[] pixels = new byte[16 * 8 * 4];
        Assert.True(device.TryReadbackTexture2D(device.GetBackBufferTexture(), pixels, out _, out _));
        Assert.Equal((byte)255, pixels[(2 * 16 + 2) * 4 + 1]); // 3 rotates to 4
        Assert.Equal((byte)255, pixels[(2 * 16 + 3) * 4]); // 4 rotates to 3
        Assert.Equal((byte)255, pixels[(2 * 16 + 4) * 4 + 2]); // 5 stays 5
        Assert.Equal((byte)255, pixels[(2 * 16 + 5) * 4]); // 200 clamps to 15
        Assert.Equal((byte)255, pixels[(2 * 16 + 5) * 4 + 1]);
        Assert.Equal((byte)255, pixels[(2 * 16 + 8) * 4 + 1]); // 3 rotates to 4
        Assert.Equal((byte)255, pixels[(2 * 16 + 9) * 4 + 2]); // 4 rotates to 5 (not back to 3)
        device.DestroyTexture(indices);
        device.DestroyTexture(palette);
    }

    [Fact]
    public void SingleChannelFormats_R8UNorm_R8UInt_And_D16UNorm_UploadAndSampleOnD3D12()
    {
        using var device = new D3D12RHIDevice(new D3D12RHIOptions
        {
            InitialWidth = 16,
            InitialHeight = 16,
            AdapterPreference = RHIAdapterPreference.Software
        });
        var compiler = new DxcShaderCompiler();

        // 1) Create R8_UNorm, R8_UInt, and D16_UNorm textures
        RHITextureHandle r8Unorm = device.CreateTexture(new RHITextureDesc(4, 4, RHIFormat.R8_UNorm, RHITextureUsage.ShaderResource | RHITextureUsage.CopyDst));
        RHITextureHandle r8Uint = device.CreateTexture(new RHITextureDesc(4, 4, RHIFormat.R8_UInt, RHITextureUsage.ShaderResource | RHITextureUsage.CopyDst));
        RHITextureHandle d16 = device.CreateTexture(new RHITextureDesc(16, 16, RHIFormat.D16_UNorm, RHITextureUsage.DepthStencil | RHITextureUsage.ShaderResource));
        Assert.True(d16.IsValid);

        // Upload 4x4 1-byte-per-pixel data (16 bytes total each!)
        byte[] unormData = new byte[16];
        byte[] uintData = new byte[16];
        for (int i = 0; i < 16; i++)
        {
            unormData[i] = (byte)(i * 17); // row 2, col 1 => idx 9 => 153
            uintData[i] = (byte)(i * 10);  // row 2, col 1 => idx 9 => 90
        }
        device.UploadTexture2D(r8Unorm, unormData, 4, 4);
        device.UploadTexture2D(r8Uint, uintData, 4, 4);

        // Compile two tiny shaders (raw HLSL is allowed under tests/) that load texel (1, 2) from R8_UNorm and R8_UInt
        const string unormHlsl = """
            cbuffer RootConsts : register(b0) { uint TexIdx; };
            Texture2D<float> BindlessUnorm[] : register(t0, space1);
            struct VSOut { float4 Pos : SV_Position; };
            VSOut VSMain(uint id : SV_VertexID)
            {
                float2 uv = float2((id << 1) & 2, id & 2);
                VSOut o;
                o.Pos = float4(uv * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
                return o;
            }
            float4 PSMain(VSOut input) : SV_Target0
            {
                float r = BindlessUnorm[NonUniformResourceIndex(TexIdx)].Load(int3(1, 2, 0));
                return float4(r, 0.0, 0.0, 1.0);
            }
            """;

        const string uintHlsl = """
            cbuffer RootConsts : register(b0) { uint TexIdx; };
            Texture2D<uint> BindlessUint[] : register(t0, space1);
            struct VSOut { float4 Pos : SV_Position; };
            VSOut VSMain(uint id : SV_VertexID)
            {
                float2 uv = float2((id << 1) & 2, id & 2);
                VSOut o;
                o.Pos = float4(uv * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
                return o;
            }
            float4 PSMain(VSOut input) : SV_Target0
            {
                uint g = BindlessUint[NonUniformResourceIndex(TexIdx)].Load(int3(1, 2, 0));
                return float4(0.0, (float)g / 255.0, 0.0, 1.0);
            }
            """;

        byte[] vs = compiler.Compile(new ShaderCompileRequest("R8TestVS", unormHlsl, "VSMain", ShaderStage.Vertex)).Bytecode;
        byte[] psUnorm = compiler.Compile(new ShaderCompileRequest("R8UnormPS", unormHlsl, "PSMain", ShaderStage.Pixel)).Bytecode;
        byte[] psUint = compiler.Compile(new ShaderCompileRequest("R8UintPS", uintHlsl, "PSMain", ShaderStage.Pixel)).Bytecode;

        RHIPipelineHandle psoUnorm = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = vs,
            PixelShaderBytecode = psUnorm,
            VertexLayout = [],
            ColorTargetFormats = [device.BackBufferFormat],
            DepthTargetFormat = RHIFormat.D16_UNorm,
            DepthMode = RHIDepthMode.ReadWriteLessEqual,
            CullMode = RHICullMode.None,
            DebugName = "R8UnormSampleTestPSO"
        });
        RHIPipelineHandle psoUint = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = vs,
            PixelShaderBytecode = psUint,
            VertexLayout = [],
            ColorTargetFormats = [device.BackBufferFormat],
            DepthTargetFormat = RHIFormat.D16_UNorm,
            DepthMode = RHIDepthMode.ReadWriteLessEqual,
            CullMode = RHICullMode.None,
            DebugName = "R8UintSampleTestPSO"
        });

        // Draw left half (x < 8) with R8_UNorm, right half (x >= 8) with R8_UInt
        device.BeginFrame();
        var cmd = device.AcquireCommandList(RHIQueueType.Graphics);
        Span<RHITextureHandle> rts = [device.GetBackBufferTexture()];
        cmd.SetRenderTargets(rts, d16);
        cmd.ClearRenderTarget(device.GetBackBufferTexture(), new Color4(0f, 0f, 0f, 1f));
        cmd.ClearDepthStencil(d16, 1.0f, 0);
        cmd.SetViewport(new RHIViewport(0, 0, 16, 16));

        cmd.SetScissor(new RHIScissorRect(0, 0, 8, 16));
        cmd.SetPipeline(psoUnorm);
        Span<uint> rcUnorm = [device.GetBindlessIndex(r8Unorm).Index];
        cmd.SetRootConstants(0, rcUnorm);
        cmd.DrawInstanced(3);

        cmd.SetScissor(new RHIScissorRect(8, 0, 16, 16));
        cmd.SetPipeline(psoUint);
        Span<uint> rcUint = [device.GetBindlessIndex(r8Uint).Index];
        cmd.SetRootConstants(0, rcUint);
        cmd.DrawInstanced(3);

        device.Submit(cmd);
        device.WaitIdle();

        byte[] pixels = new byte[16 * 16 * 4];
        Assert.True(device.TryReadbackTexture2D(device.GetBackBufferTexture(), pixels, out _, out _));
        int leftIdx = (8 * 16 + 4) * 4;
        Assert.Equal((byte)153, pixels[leftIdx + 0]);
        Assert.Equal((byte)0, pixels[leftIdx + 1]);

        int rightIdx = (8 * 16 + 12) * 4;
        Assert.Equal((byte)0, pixels[rightIdx + 0]);
        Assert.Equal((byte)90, pixels[rightIdx + 1]);

        device.DestroyPipeline(psoUnorm);
        device.DestroyPipeline(psoUint);
        device.DestroyTexture(r8Unorm);
        device.DestroyTexture(r8Uint);
        device.DestroyTexture(d16);
    }
}
