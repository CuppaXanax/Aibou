using System.Runtime.Versioning;
using Aibou.Content;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Xunit;

[assembly: SupportedOSPlatform("windows10.0")]

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class D3D12RhiIntegrationTests
{
    [Fact]
    public void D3D12RejectsAttachmentAndTlasCapacityOverflow()
    {
        using var device = new D3D12RhiDevice(new D3D12RhiOptions());
        Assert.Equal(8, device.Capabilities.MaxColorAttachments);
        Assert.Throws<ArgumentOutOfRangeException>(() => device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = default,
            PixelShaderBytecode = default,
            ColorTargetFormats = new RhiFormat[9]
        }));
        Assert.Throws<ArgumentOutOfRangeException>(() => device.CreateMeshPipeline(new RhiMeshPipelineDesc
        {
            MeshShaderBytecode = default,
            ColorTargetFormats = new RhiFormat[9]
        }));
        device.BeginFrame();
        var commands = device.AcquireCommandList();
        Assert.Throws<ArgumentOutOfRangeException>(() => commands.SetRenderTargets(new RhiTextureHandle[9]));
        if (device.Capabilities.SupportsRayTracing)
        {
            var tlas = device.CreateTopLevelAS(1);
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                device.UpdateTopLevelAS(commands, tlas, new RhiRayTracingInstance[2]));
            device.DestroyAccelerationStructure(tlas);
        }
        device.Submit(commands);
        device.EndFrame();
    }

    [Fact]
    public void D3D12Rhi_ReportsGpuPassTimestampsAndUploadBytes()
    {
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = 160;
                o.InitialHeight = 90;
            })
            .AddRenderGraph(o =>
            {
                o.Width = 160;
                o.Height = 90;
                o.ClearColor = new Aibou.Core.Math.Color4(0, 0, 0, 1);
            })
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var buffer = rhi.CreateBuffer(new RhiBufferDesc(64, RhiBufferUsage.Constant, RhiHeapType.Upload));
        host.RunFrames(1);
        var staged = rhi.CreateBuffer(new RhiBufferDesc(1024, RhiBufferUsage.Vertex | RhiBufferUsage.CopyDst));
        Assert.Throws<ArgumentOutOfRangeException>(() => rhi.UploadBufferData<uint>(staged, [1], 1022));
        Assert.Throws<ArgumentOutOfRangeException>(() => rhi.UploadBufferData<byte>(buffer, [1], ulong.MaxValue));
        rhi.DestroyBuffer(staged);
        rhi.UploadBufferData<byte>(buffer, new byte[32]);
        host.RunFrames(1);
        Assert.Equal(32UL, rhi.LastFrameUploadBytes);
        host.RunFrames(rhi.FrameLatency + 1);

        ReadOnlySpan<GpuPassTiming> passes = rhi.GetLastGpuPassTimings();
        Assert.False(passes.IsEmpty);
        Assert.True(passes[0].DurationMs > 0);
        Assert.True(passes[0].StartMs >= 0);
        Assert.Equal(rhi.LastGpuFrameTimeMs, host.Services.GetRequiredService<RendererSubsystem>().RendererMetrics.GpuFrameMilliseconds);
    }

    [Fact]
    public void D3D12Rhi_DeferredDeletionResizeAndShaderReload_WorkCleanly()
    {
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = 320;
                o.InitialHeight = 180;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = 320;
                o.Height = 180;
            })
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        host.RunFrames(3);

        // Verify fence-retired deferred deletion enqueues and retires after GPU frames complete
        var tempBuf = rhi.CreateBuffer(new RhiBufferDesc(1024, RhiBufferUsage.Vertex | RhiBufferUsage.CopyDst));
        rhi.DestroyBuffer(tempBuf);
        Assert.True(rhi.PendingDeferredReleases >= 1);

        host.RunFrames(4);
        Assert.Equal(0, rhi.PendingDeferredReleases);

        // Verify live resize + shader reload work cleanly without crashing
        renderer.Resize(480, 270);
        renderer.ReloadShaders();
        host.RunFrames(4);
        Assert.Equal(0, rhi.PendingDeferredReleases);

        byte[] readback = new byte[480 * 270 * 4];
        Assert.True(rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), readback, out uint rw, out uint rh));
        Assert.Equal(480u, rw);
        Assert.Equal(270u, rh);
    }

    [Fact]
    public void D3D12Rhi_SoftwareAdapterPreference_InitializesAndRenders()
    {
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = 160;
                o.InitialHeight = 90;
                o.AdapterPreference = RhiAdapterPreference.Software;
            })
            .AddRenderGraph(o =>
            {
                o.Width = 160;
                o.Height = 90;
            })
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        Assert.True(rhi.Capabilities.IsSoftwareAdapter);

        host.RunFrames(3);
        byte[] pixels = new byte[160 * 90 * 4];
        Assert.True(rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), pixels, out uint w, out uint h));
        Assert.Equal(160u, w);
        Assert.Equal(90u, h);
    }
}
