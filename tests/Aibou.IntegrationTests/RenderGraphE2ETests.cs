using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using System.Threading;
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

    private sealed class ConcurrentRecordingProbe
    {
        private int _active;
        private int _maximumActive;
        public int MaximumActive => Volatile.Read(ref _maximumActive);

        public void Enter()
        {
            int active = Interlocked.Increment(ref _active);
            int observed;
            while (active > (observed = Volatile.Read(ref _maximumActive)) &&
                Interlocked.CompareExchange(ref _maximumActive, active, observed) != observed)
            {
            }
            Thread.Sleep(60);
        }

        public void Exit() => Interlocked.Decrement(ref _active);
    }

    private sealed class ConcurrentClearPass(
        string name,
        uint width,
        uint height,
        Color4 color,
        ConcurrentRecordingProbe probe) : IRenderPass
    {
        private RenderGraphResourceId _target;
        public string Name => name;
        public RenderPassStage Stage => RenderPassStage.Geometry;
        public bool CanRecordConcurrently => true;
        public RhiTextureHandle Target { get; private set; }

        public void Setup(RenderGraphBuilder builder)
        {
            _target = builder.DeclareTransientTexture(name, new RhiTextureDesc(
                width, height, RhiFormat.R8G8B8A8_UNorm,
                RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource | RhiTextureUsage.CopySrc));
            builder.UseTexture(_target, RhiResourceState.RenderTarget);
        }

        public void Execute(RenderGraphContext context)
        {
            probe.Enter();
            try
            {
                Target = context.GetTexture(_target);
                context.CommandList.ClearRenderTarget(Target, color);
            }
            finally
            {
                probe.Exit();
            }
        }
    }

    private sealed class SharedHazardPass(
        bool declareResource,
        ConcurrentRecordingProbe probe) : IRenderPass
    {
        private RenderGraphResourceId _target;
        public string Name => declareResource ? "HazardWriterA" : "HazardWriterB";
        public RenderPassStage Stage => RenderPassStage.Geometry;
        public bool CanRecordConcurrently => true;

        public void Setup(RenderGraphBuilder builder)
        {
            _target = declareResource
                ? builder.DeclareTransientTexture("SharedHazardTarget", new RhiTextureDesc(
                    64, 64, RhiFormat.R8G8B8A8_UNorm,
                    RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource))
                : builder.FindTexture("SharedHazardTarget");
            builder.UseTexture(_target, RhiResourceState.RenderTarget);
        }

        public void Execute(RenderGraphContext context)
        {
            probe.Enter();
            try
            {
                context.CommandList.ClearRenderTarget(context.GetTexture(_target), Color4.Transparent);
            }
            finally
            {
                probe.Exit();
            }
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

    [Fact]
    public void RenderGraph_IndependentOptInPasses_RecordConcurrently_AndExecuteTheirClears()
    {
        var probe = new ConcurrentRecordingProbe();
        var first = new ConcurrentClearPass(
            "ParallelClearA", 64, 64, new Color4(1f, 0f, 0f, 1f), probe);
        var second = new ConcurrentClearPass(
            "ParallelClearB", 32, 32, new Color4(0f, 1f, 0f, 1f), probe);
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = 64;
                o.InitialHeight = 64;
            })
            .AddRenderGraph(o =>
            {
                o.Width = 64;
                o.Height = 64;
            })
            .AddRenderPass(_ => first)
            .AddRenderPass(_ => second)
            .Build();

        host.Start();
        host.RunFrames(4);
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        host.RunFrames(10);
        long steadyStateAllocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

        Assert.True(probe.MaximumActive > 1, "Independent opted-in passes should execute callbacks concurrently.");
        Assert.Equal(0L, steadyStateAllocated);
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        byte[] pixels = new byte[64 * 64 * 4];
        Assert.True(rhi.TryReadbackTexture2D(first.Target, pixels, out uint width, out uint height));
        Assert.Equal((64u, 64u), (width, height));
        Assert.True(pixels[0] >= 253 && pixels[1] <= 2);
        pixels = new byte[32 * 32 * 4];
        Assert.True(rhi.TryReadbackTexture2D(second.Target, pixels, out width, out height));
        Assert.Equal((32u, 32u), (width, height));
        Assert.True(pixels[0] <= 2 && pixels[1] >= 253);
    }

    [Fact]
    public void RenderGraph_PublicCompileAndExecute_KeepsCallerCommandListOwnership()
    {
        var probe = new ConcurrentRecordingProbe();
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = 64;
                o.InitialHeight = 64;
            })
            .AddRenderGraph(o =>
            {
                o.Width = 64;
                o.Height = 64;
            })
            .Build();

        host.Start();
        var device = host.Services.GetRequiredService<IRhiDevice>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        using var graph = new RenderGraph(device);
        graph.AddPass(new ConcurrentClearPass(
            "CallerOwnedClearA", 32, 32, new Color4(1f, 0f, 0f, 1f), probe));
        graph.AddPass(new ConcurrentClearPass(
            "CallerOwnedClearB", 32, 32, new Color4(0f, 1f, 0f, 1f), probe));

        device.BeginFrame();
        graph.BeginFrame();
        IRhiCommandList callerCommandList = device.AcquireCommandList();
        graph.CompileAndExecute(callerCommandList, renderer.Scene, renderer, device.CurrentFrameIndex, 0d);
        Assert.Equal(0, graph.LastFrameParallelPassCount);
        Assert.Equal(1, probe.MaximumActive);
        device.Submit(callerCommandList);
        device.EndFrame();
        device.WaitIdle();
    }

    [Fact]
    public void RenderGraph_ConflictingOptInPasses_AreRecordedSerially()
    {
        var probe = new ConcurrentRecordingProbe();
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = 64;
                o.InitialHeight = 64;
            })
            .AddRenderGraph(o =>
            {
                o.Width = 64;
                o.Height = 64;
            })
            .AddRenderPass(_ => new SharedHazardPass(true, probe))
            .AddRenderPass(_ => new SharedHazardPass(false, probe))
            .Build();

        host.Start();
        host.RunFrames(1);

        Assert.Equal(1, probe.MaximumActive);
    }
}
