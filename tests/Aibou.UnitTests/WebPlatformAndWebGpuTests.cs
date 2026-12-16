using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Platform;
using Aibou.Platform.Web;
using Aibou.Rendering;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;
using Aibou.Rhi.WebGpu;
using Xunit;

namespace Aibou.UnitTests;

public sealed class WebPlatformAndWebGpuTests
{
    private sealed class MinimalWebPass : IRenderPass
    {
        private RenderGraphResourceId _bb;
        public string Name => "MinimalWebPass";
        public RenderPassStage Stage => RenderPassStage.Geometry;

        public void Setup(RenderGraphBuilder builder)
        {
            _bb = builder.FindTexture("BackBuffer");
            builder.UseTexture(_bb, RhiResourceState.RenderTarget);
        }

        public void Execute(RenderGraphContext context)
        {
            context.CommandList.ClearRenderTarget(context.GetTexture(_bb), Color4.CornflowerBlue);
            context.CommandList.DrawInstanced(3);
        }
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000", Justification = "The host-owned WebGPU device disposes its bridge during host shutdown.")]
    public void WebPlatformAndWebGpuRhi_RunRenderGraphAndHandleDomEventsWithoutWindowsDependencies()
    {
        var bridge = new NullWebGpuBridge();
        using var host = AibouHostBuilder.Create()
            .UseWebPlatform(o =>
            {
                o.Width = 800;
                o.Height = 600;
            })
            .UseWebGpuRhi(o =>
            {
                o.InitialWidth = 800;
                o.InitialHeight = 600;
                o.Bridge = bridge;
            })
            .AddRenderGraph(o =>
            {
                o.Width = 800;
                o.Height = 600;
            })
            .AddRenderPass(_ => new MinimalWebPass())
            .Build();

        host.Start();
        var webPlatform = host.Services.GetRequiredService<WebPlatformSubsystem>();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        Assert.Equal("WebGPU", rhi.BackendName);
        Assert.True(rhi.Capabilities.SupportsIndirectDraw);

        // Simulate DOM keyboard + resize events
        webPlatform.DomInput.OnDomKey(KeyCode.W, down: true);
        webPlatform.CanvasWindow.NotifyDomResize(1024, 768, devicePixelRatio: 2.0f);

        Assert.True(webPlatform.Window.TryConsumeResize(out uint w, out uint h));
        Assert.Equal(1024u, w);
        Assert.Equal(768u, h);
        Assert.Equal(2.0f, webPlatform.Window.DpiScale);
        renderer.Resize(w, h);
        Assert.Equal(1024u, bridge.SurfaceWidth);

        host.RunFrames(5);
        Assert.Equal(5, bridge.SubmittedFrames);
        Assert.Equal(5, bridge.RecordedDrawCalls);
    }
}
