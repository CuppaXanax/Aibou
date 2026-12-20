using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class RenderGraphE2ETests
{
    private sealed class TransientAliasProbe
    {
        public RhiTextureHandle First;
        public RhiTextureHandle Second;
    }

    private sealed class TransientTargetPass(string name, bool first, TransientAliasProbe probe) : IRenderPass
    {
        private RenderGraphResourceId _target;
        public string Name => name;
        public RenderPassStage Stage => RenderPassStage.Geometry;

        public void Setup(RenderGraphBuilder builder)
        {
            _target = builder.DeclareTransientTexture(name, new RhiTextureDesc(
                128, 128, RhiFormat.R8G8B8A8_UNorm,
                RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource));
            builder.UseTexture(_target, RhiResourceState.RenderTarget);
        }

        public void Execute(RenderGraphContext context)
        {
            RhiTextureHandle handle = context.GetTexture(_target);
            if (first)
            {
                probe.First = handle;
            }
            else
            {
                probe.Second = handle;
            }
            context.CommandList.ClearRenderTarget(handle, Color4.Transparent);
        }
    }

    private sealed class SolidColor2DPass(Color4 clearColor) : IRenderPass
    {
        private RenderGraphResourceId _backBuffer;
        public string Name => "SolidColor2DPass";
        public RenderPassStage Stage => RenderPassStage.Geometry;

        public void Setup(RenderGraphBuilder builder)
        {
            _backBuffer = builder.FindTexture("BackBuffer");
            builder.UseTexture(_backBuffer, RhiResourceState.RenderTarget);
        }

        public void Execute(RenderGraphContext context)
        {
            context.CommandList.ClearRenderTarget(context.GetTexture(_backBuffer), clearColor);
        }
    }

    [Fact]
    public void BareRenderGraph_Custom2DPass_RendersExactPixelsWithZero3DOverheadAndZeroAllocations()
    {
        var profiler = new FrameProfiler(128);
        var transientProbe = new TransientAliasProbe();
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = 128;
                o.InitialHeight = 128;
            })
            .AddRenderGraph(o =>
            {
                o.Width = 128;
                o.Height = 128;
            })
            .AddRenderPass(_ => new TransientTargetPass("TransientFirst", true, transientProbe))
            .AddRenderPass(_ => new TransientTargetPass("TransientSecond", false, transientProbe))
            .AddRenderPass(_ => new SolidColor2DPass(new Color4(0.0f, 1.0f, 0.5f, 1.0f)))
            .UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        Assert.Equal(3, renderer.RenderGraphPassesCount);

        host.RunFrames(35);
        profiler.Reset();
        host.RunFrames(30);

        Assert.Equal(transientProbe.First, transientProbe.Second);
        byte[] transientRgba = new byte[128 * 128 * 4];
        Assert.True(rhi.TryReadbackTexture2D(transientProbe.First, transientRgba, out uint transientWidth, out uint transientHeight));
        Assert.Equal((128u, 128u), (transientWidth, transientHeight));
        Assert.InRange(transientRgba[0], (byte)0, (byte)1);
        Assert.InRange(transientRgba[1], (byte)0, (byte)1);
        Assert.InRange(transientRgba[2], (byte)0, (byte)1);
        Assert.InRange(transientRgba[3], (byte)0, (byte)1);
        var summary = profiler.ComputeSummary(warmupFramesToSkip: 0);
        Assert.Equal(0, summary.TotalManagedAllocatedBytes);

        byte[] rgba = new byte[128 * 128 * 4];
        Assert.True(rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), rgba, out uint w, out uint h));
        Assert.Equal(128u, w);
        Assert.Equal(128u, h);
        Assert.True(rgba[0] <= 2 && rgba[1] >= 253 && rgba[2] >= 125 && rgba[2] <= 130);
    }
}
