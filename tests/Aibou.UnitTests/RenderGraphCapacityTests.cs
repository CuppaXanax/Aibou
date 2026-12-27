using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.RenderGraph;
using Aibou.RHI;
using Aibou.RHI.WebGpu;
using Xunit;

namespace Aibou.UnitTests;

public sealed class RenderGraphCapacityTests
{
    private static readonly RHITextureDesc Target = new(1, 1, RHIFormat.R8G8B8A8_UNorm, RHITextureUsage.RenderTarget);

    [Fact]
    public void InspectionCannotReadPreviousFrameAndExpiresAfterRequestedFrame()
    {
        using var device = new WebGpuRHIDevice(new() { Bridge = new NullWebGpuBridge() });
        using var graph = new RenderGraph(device);
        var cmd = new RecordingCommands();
        graph.AddPass(new Pass("inspect", builder =>
            builder.UseTexture(builder.DeclareTransientTexture("target", Target), RHIResourceState.RenderTarget)));
        graph.BeginFrame();
        graph.CompileAndExecute(cmd, null!, null!, 3, 0);
        graph.RequestResourceInspection("target", -1, 128);
        Assert.Throws<InvalidOperationException>(() => graph.CaptureRequestedResourceInspection());
        graph.BeginFrame();
        graph.CompileAndExecute(cmd, null!, null!, 4, 0);
        graph.BeginFrame();
        var result = Assert.IsType<RenderGraphResourceInspection>(graph.CaptureRequestedResourceInspection());
        Assert.Equal(RenderGraphInspectionStatus.SnapshotExpired, result.Status);
        Assert.Equal(4UL, result.FrameIndex);
        Assert.Null(graph.CaptureRequestedResourceInspection());
    }

    [Fact]
    public void RequestedInspectionAddsCopySourceUsageAndReportsUnsupportedBackendReadback()
    {
        using var device = new WebGpuRHIDevice(new() { Bridge = new NullWebGpuBridge() });
        using var graph = new RenderGraph(device);
        var cmd = new RecordingCommands();
        graph.AddPass(new Pass("inspect", builder =>
        {
            RenderGraphResourceId target = builder.DeclareTransientTexture(
                "InspectionTarget",
                new RHITextureDesc(8, 4, RHIFormat.R8G8B8A8_UNorm,
                    RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource));
            builder.UseTexture(target, RHIResourceState.RenderTarget);
        }));

        graph.RequestResourceInspection("InspectionTarget", -1, 1024);
        graph.BeginFrame();
        graph.CompileAndExecute(cmd, null!, null!, 3, 0);

        RenderGraphCapture capture = graph.Capture("test", 0, 0, 8, 8);
        Assert.Contains(capture.Resources, resource =>
            resource.Name == "InspectionTarget" &&
            (resource.Description.Usage & RHITextureUsage.CopySrc) != 0);
        RenderGraphResourceInspection inspection = Assert.IsType<RenderGraphResourceInspection>(
            graph.CaptureRequestedResourceInspection());
        Assert.Equal(RenderGraphInspectionStatus.ReadbackUnavailable, inspection.Status);
    }

    [Fact]
    public void RequestedIntermediateTextureDoesNotAliasWithLaterCompatibleLifetime()
    {
        using var device = new WebGpuRHIDevice(new() { Bridge = new NullWebGpuBridge() });
        using var graph = new RenderGraph(device);
        var cmd = new RecordingCommands();
        RenderGraphResourceId target = default;
        RenderGraphResourceId later = default;
        var handles = new RHITextureHandle[2];
        var desc = new RHITextureDesc(8, 4, RHIFormat.R16G16B16A16_Float,
            RHITextureUsage.CopyDst | RHITextureUsage.ShaderResource | RHITextureUsage.CopySrc);
        graph.AddPass(new Pass("inspect-target", builder =>
        {
            var (source, _) = builder.DeclareHistoryTexture("source", desc);
            target = builder.DeclareTransientTexture("InspectionTarget", desc);
            builder.CopyTexture(source, target);
            builder.UseTexture(target, RHIResourceState.ShaderResource);
        }, context => handles[0] = context.GetTexture(target)));
        graph.AddPass(new Pass("later-compatible", builder =>
        {
            later = builder.DeclareTransientTexture("LaterTarget", desc);
            builder.CopyTexture(builder.FindTexture("source"), later);
        }, context => handles[1] = context.GetTexture(later)));

        graph.BeginFrame();
        graph.CompileAndExecute(cmd, null!, null!, 2, 0);
        Assert.Equal(handles[0], handles[1]);

        graph.RequestResourceInspection("InspectionTarget", -1, 1024);
        graph.BeginFrame();
        graph.CompileAndExecute(cmd, null!, null!, 3, 0);

        Assert.NotEqual(handles[0], handles[1]);
        Assert.False(graph.LastFrameResourceLifetimes[target.Index].IsAliased);
        Assert.False(graph.LastFrameResourceLifetimes[later.Index].IsAliased);
        graph.BeginFrame();
        graph.CompileAndExecute(cmd, null!, null!, 4, 0);
        Assert.Equal(handles[0], handles[1]);
    }

    [Theory]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(257)]
    [InlineData(510)]
    public void Growth_PreservesExternalTransientAndPairedHistoryIds(int imports)
    {
        using var device = new WebGpuRHIDevice(new() { Bridge = new NullWebGpuBridge() });
        using var graph = new RenderGraph(device);
        RHITextureHandle lastCurrent = default;
        for (int frame = 0; frame < 2; frame++)
        {
            graph.BeginFrame();
            for (int i = 0; i < imports; i++)
            {
                graph.ImportExternalTexture("external", new((uint)i + 1), RHIResourceState.Common);
            }

            var (current, previous) = graph.DeclareHistoryTexture("history", Target);
            var transient = graph.DeclareTransientTexture("scratch", Target);
            Assert.Equal((imports, imports + 1, imports + 2), (current.Index, previous.Index, transient.Index));
            Assert.Equal(new RHITextureHandle(1), graph.GetTextureHandle(new(0)));
            Assert.Equal(new RHITextureHandle((uint)imports), graph.GetTextureHandle(new(imports - 1)));
            Assert.True(graph.GetTextureHandle(transient).IsValid);
            Assert.True(graph.GetTextureHandle(current).IsValid);
            Assert.NotEqual(graph.GetTextureHandle(current), graph.GetTextureHandle(previous));
            if (frame > 0)
            {
                Assert.Equal(lastCurrent, graph.GetTextureHandle(previous));
            }
            lastCurrent = graph.GetTextureHandle(current);
        }
    }

    [Theory]
    [InlineData(32)]
    [InlineData(33)]
    [InlineData(65)]
    [InlineData(1025)]
    public void UsageTransitions_FlushInOrderIncludingRemainderAndRepeatedUav(int count)
    {
        using var device = new WebGpuRHIDevice(new() { Bridge = new NullWebGpuBridge() });
        using var graph = new RenderGraph(device);
        var cmd = new RecordingCommands();
        graph.AddPass(new Pass("transitions", b =>
        {
            for (int i = 0; i < count; i++)
            {
                b.UseTexture(new(i % 2), RHIResourceState.UnorderedAccess);
            }
        }));
        graph.BeginFrame();
        graph.ImportExternalTexture("a", new(1), RHIResourceState.Common);
        graph.ImportExternalTexture("b", new(2), RHIResourceState.Common);
        graph.CompileAndExecute(cmd, null!, null!, 0, 0);

        Assert.Equal(count, graph.LastFrameCost.Usages);
        Assert.Equal(count, graph.LastFrameBarrierCount);
        Assert.Equal(count, graph.LastFrameCost.Barriers);
        Assert.Equal(count, cmd.Barriers.Count);
        Assert.All(cmd.BatchSizes, size => Assert.InRange(size, 1, 32));
        for (int i = 0; i < count; i++)
        {
            var barrier = cmd.Barriers[i];
            Assert.Equal(new RHITextureHandle((uint)(1 + i % 2)), barrier.Texture);
            Assert.Equal(i < 2 ? RHIResourceState.Common : RHIResourceState.UnorderedAccess, barrier.Before);
            Assert.Equal(RHIResourceState.UnorderedAccess, barrier.After);
        }
    }

    [Theory]
    [InlineData(130)]
    [InlineData(257)]
    public void LargeFrame_ReusesTablesAndExecutesCopiesAndProfilesInOrder(int imports)
    {
        using var device = new WebGpuRHIDevice(new() { Bridge = new NullWebGpuBridge() });
        using var graph = new RenderGraph(device);
        var cmd = new RecordingCommands();
        graph.AddPass(new Pass("work", b =>
        {
            for (int i = 0; i < 129; i++)
            {
                b.CopyTexture(new(i), new(i + 1));
            }
            for (int i = 0; i < 1025; i++)
            {
                b.UseTexture(new(imports - 1), RHIResourceState.UnorderedAccess);
            }
        }));
        for (int i = 1; i <= 64; i++)
        {
            graph.AddPass(new Pass($"pass{i}"));
        }

        AllocationGate.AssertZeroAllocation(() =>
        {
            cmd.Barriers.Clear();
            cmd.BatchSizes.Clear();
            cmd.Copies.Clear();
            graph.BeginFrame();
            for (uint i = 1; i <= imports; i++)
            {
                graph.ImportExternalTexture("external", new(i), RHIResourceState.Common);
            }
            graph.CompileAndExecute(cmd, null!, null!, 0, 0);
        }, warmupFrames: 4, measuredFrames: 10);

        Assert.Equal(129, graph.LastFrameCost.Copies);
        Assert.Equal(129, cmd.Copies.Count);
        for (uint i = 1; i <= 129; i++)
        {
            Assert.Equal((i, i + 1), cmd.Copies[(int)i - 1]);
        }
        Assert.Equal(258 + 1025, graph.LastFrameCost.Barriers);
        Assert.Equal(65, graph.LastPassProfiles.Length);
        for (int i = 0; i < graph.PassCount; i++)
        {
            Assert.Equal(graph.Passes[i].Name, graph.LastPassProfiles[i].PassName);
        }
    }

    [Fact]
    public void Cost_AccumulatesExecutedScopesWithoutExternalsAndResetsForEmptyFrame()
    {
        using var device = new WebGpuRHIDevice(new() { Bridge = new NullWebGpuBridge() });
        using var graph = new RenderGraph(device);
        var cmd = new RecordingCommands();
        var pass = new Pass("view", b => b.UseTexture(b.DeclareTransientTexture("color", Target), RHIResourceState.ShaderResource));
        graph.AddPass(pass);
        graph.BeginFrame();
        for (int view = 0; view < 2; view++)
        {
            graph.CompileAndExecuteScoped(cmd, null!, null!, 0, 0, RenderPassScope.PerView, view, 1, 1, 1, 1, 1, 1, uint.MaxValue);
        }
        Assert.Equal(new RenderGraphCost(2, 2, 2, 0, 2), graph.LastFrameCost);
        graph.RemovePass(pass);
        graph.BeginFrame();
        graph.CompileAndExecute(cmd, null!, null!, 1, 0);
        Assert.Equal(default(RenderGraphCost), graph.LastFrameCost);
        Assert.True(graph.LastPassProfiles.IsEmpty);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(256)]
    public void ExternalBackBufferReturnsToPresentOnFirstFrameAndAfterResourceGrowth(int unrelatedTextures)
    {
        using var device = new WebGpuRHIDevice(new() { Bridge = new NullWebGpuBridge() });
        using var graph = new RenderGraph(device);
        var cmd = new RecordingCommands();
        RenderGraphResourceId backBuffer = default;
        var backBufferHandle = new RHITextureHandle(1000);
        graph.AddPass(new Pass("back-buffer-state", b =>
        {
            backBuffer = b.FindTexture("BackBuffer");
            b.UseTexture(backBuffer, RHIResourceState.ShaderResource);
        }));

        graph.BeginFrame();
        for (int i = 0; i < unrelatedTextures; i++)
        {
            graph.ImportExternalTexture($"external-{i}", new((uint)i + 1), RHIResourceState.Common);
        }
        graph.ImportExternalTexture("BackBuffer", backBufferHandle, RHIResourceState.RenderTarget);
        graph.CompileAndExecute(cmd, null!, null!, 0, 0);

        Assert.Contains(cmd.Barriers, barrier =>
            barrier.Texture == backBufferHandle &&
            barrier.Before == RHIResourceState.ShaderResource &&
            barrier.After == RHIResourceState.Present);
    }

    [Fact]
    public void BackendWithoutOutOfPassClearFallsBackForSequentialRenderTargetLifetimes()
    {
        var bridge = new NullWebGpuBridge();
        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions { Bridge = bridge });
        using var graph = new RenderGraph(device);
        var cmd = new RecordingCommands();
        var handles = new List<RHITextureHandle>();
        RenderGraphResourceId first = default;
        RenderGraphResourceId second = default;
        var desc = new RHITextureDesc(8, 4, RHIFormat.R8G8B8A8_UNorm,
            RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource);
        graph.AddPass(new Pass("first", b =>
        {
            first = b.DeclareTransientTexture("first", desc);
            b.UseTexture(first, RHIResourceState.RenderTarget);
        }, c => handles.Add(c.GetTexture(first))));
        graph.AddPass(new Pass("second", b =>
        {
            second = b.DeclareTransientTexture("second", desc);
            b.UseTexture(second, RHIResourceState.RenderTarget);
        }, c => handles.Add(c.GetTexture(second))));

        graph.BeginFrame();
        graph.CompileAndExecute(cmd, null!, null!, 0, 0);

        Assert.NotEqual(handles[0], handles[1]);
        Assert.Empty(cmd.ColorClears);
        Assert.Equal(2, graph.LastFrameResourceLifetimes.Length);
        Assert.Equal((0, 0, false), (
            graph.LastFrameResourceLifetimes[0].FirstPass,
            graph.LastFrameResourceLifetimes[0].LastPass,
            graph.LastFrameResourceLifetimes[0].IsAliased));
        Assert.Equal((1, 1, false), (
            graph.LastFrameResourceLifetimes[1].FirstPass,
            graph.LastFrameResourceLifetimes[1].LastPass,
            graph.LastFrameResourceLifetimes[1].IsAliased));
        Assert.Equal(8 * 4 * 4 * 2UL, graph.LastFrameTransientMemory.LogicalBytes);
        Assert.Equal(8 * 4 * 4 * 2UL, graph.LastFrameTransientMemory.PhysicalBytes);
        Assert.Equal(0UL, graph.LastFrameTransientMemory.SavedBytes);
        Assert.Equal(2, graph.LastFrameTransientMemory.PhysicalTextureCount);
        Assert.Equal(8 * 4 * 4UL, graph.LastFrameTransientMemory.PeakLiveBytes);
    }

    [Fact]
    public void OverlappingAndReadFirstTransientLifetimesFallBackToDistinctTextures()
    {
        using var device = new WebGpuRHIDevice(new() { Bridge = new NullWebGpuBridge() });
        using var graph = new RenderGraph(device);
        var cmd = new RecordingCommands();
        RenderGraphResourceId first = default;
        RenderGraphResourceId second = default;
        RHITextureHandle firstHandle = default;
        RHITextureHandle secondHandle = default;
        var desc = new RHITextureDesc(4, 4, RHIFormat.R8G8B8A8_UNorm,
            RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource);
        graph.AddPass(new Pass("overlap", b =>
        {
            first = b.DeclareTransientTexture("overlap-a", desc);
            second = b.DeclareTransientTexture("overlap-b", desc);
            b.UseTexture(first, RHIResourceState.RenderTarget);
            b.UseTexture(second, RHIResourceState.RenderTarget);
        }, c =>
        {
            firstHandle = c.GetTexture(first);
            secondHandle = c.GetTexture(second);
        }));
        graph.AddPass(new Pass("read-first", b =>
        {
            var read = b.DeclareTransientTexture("read-first", desc);
            b.UseTexture(read, RHIResourceState.ShaderResource);
        }));

        graph.BeginFrame();
        graph.CompileAndExecute(cmd, null!, null!, 0, 0);

        Assert.NotEqual(firstHandle, secondHandle);
        Assert.Equal(3, graph.LastFrameTransientMemory.PhysicalTextureCount);
        Assert.Equal(0UL, graph.LastFrameTransientMemory.SavedBytes);
    }

    [Fact]
    public void FullTextureCopyMayBeginAnAliasedLifetimeAndTransitionsFromPreviousOwnerState()
    {
        using var device = new WebGpuRHIDevice(new() { Bridge = new NullWebGpuBridge() });
        using var graph = new RenderGraph(device);
        var cmd = new RecordingCommands();
        RenderGraphResourceId first = default;
        RenderGraphResourceId source = default;
        RenderGraphResourceId destination = default;
        RHITextureHandle firstHandle = default;
        RHITextureHandle sourceHandle = default;
        var desc = new RHITextureDesc(4, 4, RHIFormat.R8G8B8A8_UNorm,
            RHITextureUsage.ShaderResource | RHITextureUsage.CopySrc | RHITextureUsage.CopyDst);
        graph.AddPass(new Pass("first-copy", b =>
        {
            (source, _) = b.DeclareHistoryTexture("history-source", desc);
            first = b.DeclareTransientTexture("rendered", desc);
            b.CopyTexture(source, first);
            b.UseTexture(first, RHIResourceState.ShaderResource);
        }, c =>
        {
            firstHandle = c.GetTexture(first);
            sourceHandle = c.GetTexture(source);
        }));
        graph.AddPass(new Pass("copy", b =>
        {
            source = b.FindTexture("history-source");
            destination = b.DeclareTransientTexture("copied", desc);
            b.CopyTexture(source, destination);
        }));

        graph.BeginFrame();
        graph.CompileAndExecute(cmd, null!, null!, 0, 0);

        Assert.Equal(firstHandle, graph.GetTextureHandle(destination));
        Assert.Equal(2, cmd.Copies.Count);
        Assert.All(cmd.Copies, copy => Assert.Equal((sourceHandle.Value, firstHandle.Value), copy));
        Assert.Contains(cmd.Barriers, barrier =>
            barrier.Texture == firstHandle &&
            barrier.Before == RHIResourceState.ShaderResource &&
            barrier.After == RHIResourceState.CopyDest);
        Assert.True(graph.LastFrameResourceLifetimes[destination.Index].IsAliased);
    }

    [Fact]
    public void SplitViewScopesPreserveFinalAliasStateAcrossLaterViewsAndFrames()
    {
        using var device = new WebGpuRHIDevice(new() { Bridge = new NullWebGpuBridge() });
        using var graph = new RenderGraph(device);
        var cmd = new RecordingCommands();
        RenderGraphResourceId history = default;
        RenderGraphResourceId first = default;
        RenderGraphResourceId second = default;
        var firstHandles = new RHITextureHandle[2];
        var secondHandles = new RHITextureHandle[2];
        var desc = new RHITextureDesc(4, 4, RHIFormat.R8G8B8A8_UNorm,
            RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource |
            RHITextureUsage.CopySrc | RHITextureUsage.CopyDst);
        graph.AddPass(new Pass("copy-first", b =>
        {
            (history, _) = b.DeclareHistoryTexture("history", desc);
            first = b.DeclareTransientTexture("GiTransientA", desc);
            b.CopyTexture(history, first);
            b.UseTexture(first, RHIResourceState.ShaderResource);
        }, c => firstHandles[c.ViewIndex] = c.GetTexture(first)));
        graph.AddPass(new Pass("copy-second", b =>
        {
            history = b.FindTexture("history");
            second = b.DeclareTransientTexture("GiTransientB", desc);
            b.CopyTexture(history, second);
            b.UseTexture(second, RHIResourceState.RenderTarget);
        }, c => secondHandles[c.ViewIndex] = c.GetTexture(second)));

        graph.BeginFrame();
        for (int view = 0; view < 2; view++)
        {
            graph.CompileAndExecuteScoped(cmd, null!, null!, 0, 0, RenderPassScope.PerView, view,
                4, 4, 4, 4, 4, 4, uint.MaxValue);
        }

        Assert.Equal(firstHandles[0], secondHandles[0]);
        Assert.Equal(firstHandles[1], secondHandles[1]);
        Assert.NotEqual(firstHandles[0], firstHandles[1]);

        cmd.Barriers.Clear();
        graph.BeginFrame();
        for (int view = 0; view < 2; view++)
        {
            graph.CompileAndExecuteScoped(cmd, null!, null!, 1, 0, RenderPassScope.PerView, view,
                4, 4, 4, 4, 4, 4, uint.MaxValue);
        }

        Assert.Contains(cmd.Barriers, barrier =>
            barrier.Texture == firstHandles[0] &&
            barrier.Before == RHIResourceState.RenderTarget &&
            barrier.After == RHIResourceState.CopyDest);
    }

    [Fact]
    public void SharedBeforeViewCopyTargetsDoNotAliasBeforeLaterPerViewSampling()
    {
        using var device = new WebGpuRHIDevice(new() { Bridge = new NullWebGpuBridge() });
        using var graph = new RenderGraph(device);
        var cmd = new RecordingCommands();
        RenderGraphResourceId history = default;
        RenderGraphResourceId atlas = default;
        RenderGraphResourceId rsmDepth = default;
        RHITextureHandle atlasHandle = default;
        RHITextureHandle rsmHandle = default;
        RHITextureHandle sampledAtlasHandle = default;
        var desc = new RHITextureDesc(8, 8, RHIFormat.R8G8B8A8_UNorm,
            RHITextureUsage.ShaderResource | RHITextureUsage.CopySrc | RHITextureUsage.CopyDst);
        graph.AddPass(new Pass("shared-atlas", b =>
        {
            (history, _) = b.DeclareHistoryTexture("shared-history", desc);
            atlas = b.DeclareTransientTexture("LocalShadowAtlas", desc);
            b.CopyTexture(history, atlas);
        }, c => atlasHandle = c.GetTexture(atlas), RenderPassScope.BeforeViews));
        graph.AddPass(new Pass("shared-rsm", b =>
        {
            history = b.FindTexture("shared-history");
            rsmDepth = b.DeclareTransientTexture("RsmDepth", desc);
            b.CopyTexture(history, rsmDepth);
        }, c => rsmHandle = c.GetTexture(rsmDepth), RenderPassScope.BeforeViews));
        graph.AddPass(new Pass("sample-shared-atlas", b =>
        {
            atlas = b.FindTexture("LocalShadowAtlas");
            b.UseTexture(atlas, RHIResourceState.ShaderResource);
        }, c => sampledAtlasHandle = c.GetTexture(atlas), RenderPassScope.PerView));

        graph.BeginFrame();
        graph.CompileAndExecuteScoped(cmd, null!, null!, 0, 0, RenderPassScope.BeforeViews, -1,
            8, 8, 8, 8, 8, 8, uint.MaxValue);
        graph.CompileAndExecuteScoped(cmd, null!, null!, 0, 0, RenderPassScope.PerView, 0,
            8, 8, 8, 8, 8, 8, uint.MaxValue);

        Assert.NotEqual(atlasHandle, rsmHandle);
        Assert.Equal(atlasHandle, sampledAtlasHandle);
        Assert.All(graph.LastFrameResourceLifetimes.ToArray().Where(resource =>
                resource.Name is "LocalShadowAtlas" or "RsmDepth"),
            resource => Assert.False(resource.IsAliased));
    }

    [Fact]
    public void PeakMemoryIncludesSharedResourcesThatOverlapPerViewLifetimes()
    {
        using var device = new WebGpuRHIDevice(new() { Bridge = new NullWebGpuBridge() });
        using var graph = new RenderGraph(device);
        var cmd = new RecordingCommands();
        RenderGraphResourceId history = default;
        RenderGraphResourceId shared = default;
        RenderGraphResourceId perView = default;
        var desc = new RHITextureDesc(8, 8, RHIFormat.R8G8B8A8_UNorm,
            RHITextureUsage.ShaderResource | RHITextureUsage.CopySrc | RHITextureUsage.CopyDst);
        graph.AddPass(new Pass("shared-producer", b =>
        {
            (history, _) = b.DeclareHistoryTexture("shared-memory-history", desc);
            shared = b.DeclareTransientTexture("shared-memory", desc);
            b.CopyTexture(history, shared);
        }, scope: RenderPassScope.BeforeViews));
        graph.AddPass(new Pass("view-consumer", b =>
        {
            shared = b.FindTexture("shared-memory");
            perView = b.DeclareTransientTexture("per-view-memory", desc);
            b.UseTexture(shared, RHIResourceState.ShaderResource);
            b.UseTexture(perView, RHIResourceState.ShaderResource);
        }));

        graph.BeginFrame();
        graph.CompileAndExecuteScoped(cmd, null!, null!, 0, 0, RenderPassScope.BeforeViews, -1,
            8, 8, 8, 8, 8, 8, uint.MaxValue);
        graph.CompileAndExecuteScoped(cmd, null!, null!, 0, 0, RenderPassScope.PerView, 0,
            8, 8, 8, 8, 8, 8, uint.MaxValue);

        Assert.Equal(8 * 8 * 4 * 2UL, graph.LastFrameTransientMemory.PeakLiveBytes);
    }

    [Fact]
    public void BeforeViewsPassRunsOnceWhileTheFrameExecutesMultipleScreenViews()
    {
        using var device = new WebGpuRHIDevice(new() { Bridge = new NullWebGpuBridge() });
        using var graph = new RenderGraph(device);
        var cmd = new RecordingCommands();
        int beforeViewsExecutions = 0;
        graph.AddPass(new Pass(
            "shared-local-shadow",
            execute: _ => beforeViewsExecutions++,
            scope: RenderPassScope.BeforeViews));

        graph.BeginFrame();
        graph.CompileAndExecuteScoped(cmd, null!, null!, 0, 0, RenderPassScope.BeforeViews, -1,
            8, 8, 8, 8, 8, 8, uint.MaxValue);
        for (int viewIndex = 0; viewIndex < ScreenViewCollection.MaxViews; viewIndex++)
        {
            graph.CompileAndExecuteScoped(cmd, null!, null!, 0, 0, RenderPassScope.PerView, viewIndex,
                8, 8, 8, 8, 8, 8, uint.MaxValue);
        }

        Assert.Equal(1, beforeViewsExecutions);
    }

    [Fact]
    public void PruningAliasedPoolDestroysOrphanAndSharedPhysicalTextureExactlyOnce()
    {
        var bridge = new NullWebGpuBridge();
        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions { Bridge = bridge });
        var graph = new RenderGraph(device);
        var cmd = new RecordingCommands();
        RenderGraphResourceId history = default;
        RenderGraphResourceId first = default;
        RenderGraphResourceId second = default;
        var desc = new RHITextureDesc(4, 4, RHIFormat.R8G8B8A8_UNorm,
            RHITextureUsage.ShaderResource | RHITextureUsage.CopySrc | RHITextureUsage.CopyDst);
        var firstPass = new Pass("first-copy", b =>
        {
            (history, _) = b.DeclareHistoryTexture("history", desc);
            first = b.DeclareTransientTexture("first", desc);
            b.CopyTexture(history, first);
        });
        var secondPass = new Pass("second-copy", b =>
        {
            history = b.FindTexture("history");
            second = b.DeclareTransientTexture("second", desc);
            b.CopyTexture(history, second);
        });
        graph.AddPass(firstPass);
        graph.AddPass(secondPass);

        graph.BeginFrame();
        graph.CompileAndExecute(cmd, null!, null!, 0, 0);
        Assert.Equal(1, bridge.TexturesDestroyed);

        graph.RemovePass(firstPass);
        graph.RemovePass(secondPass);
        graph.BeginFrame();
        graph.CompileAndExecute(cmd, null!, null!, 1, 0);
        Assert.Equal(2, bridge.TexturesDestroyed);
        graph.Dispose();
    }

    [Fact]
    public void SharedTransientPruningWaitsUntilAfterViewsScope()
    {
        var bridge = new NullWebGpuBridge();
        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions { Bridge = bridge });
        using var graph = new RenderGraph(device);
        var cmd = new RecordingCommands();
        var desc = new RHITextureDesc(4, 4, RHIFormat.R8G8B8A8_UNorm,
            RHITextureUsage.ShaderResource | RHITextureUsage.CopySrc | RHITextureUsage.CopyDst);
        var producer = new Pass("shared-resource", b =>
        {
            var (history, _) = b.DeclareHistoryTexture("shared-prune-history", desc);
            var texture = b.DeclareTransientTexture("shared-prune-target", desc);
            b.CopyTexture(history, texture);
        }, scope: RenderPassScope.BeforeViews);
        graph.AddPass(producer);

        graph.BeginFrame();
        graph.CompileAndExecuteScoped(cmd, null!, null!, 0, 0, RenderPassScope.BeforeViews, -1,
            4, 4, 4, 4, 4, 4, uint.MaxValue);
        Assert.Equal(0, bridge.TexturesDestroyed);

        graph.RemovePass(producer);
        graph.BeginFrame();
        graph.CompileAndExecuteScoped(cmd, null!, null!, 1, 0, RenderPassScope.BeforeViews, -1,
            4, 4, 4, 4, 4, 4, uint.MaxValue);
        Assert.Equal(0, bridge.TexturesDestroyed);
        graph.CompileAndExecuteScoped(cmd, null!, null!, 1, 0, RenderPassScope.PerView, 0,
            4, 4, 4, 4, 4, 4, uint.MaxValue);
        Assert.Equal(0, bridge.TexturesDestroyed);
        graph.CompileAndExecuteScoped(cmd, null!, null!, 1, 0, RenderPassScope.AfterViews, -1,
            4, 4, 4, 4, 4, 4, uint.MaxValue);
        Assert.Equal(1, bridge.TexturesDestroyed);
    }

    [Fact]
    public void GiProbePingPongTransientHandlesRemainDistinctAndStableAcrossFrames()
    {
        using var device = new WebGpuRHIDevice(new() { Bridge = new NullWebGpuBridge() });
        using var graph = new RenderGraph(device);
        var cmd = new RecordingCommands();
        RenderGraphResourceId history = default;
        RenderGraphResourceId probesA = default;
        RenderGraphResourceId probesB = default;
        RenderGraphResourceId laterCompatible = default;
        var aHandles = new RHITextureHandle[2];
        var bHandles = new RHITextureHandle[2];
        var laterHandles = new RHITextureHandle[2];
        var desc = new RHITextureDesc(6, 4, RHIFormat.R16G16B16A16_Float,
            RHITextureUsage.CopySrc | RHITextureUsage.CopyDst);
        graph.AddPass(new Pass("probe-ping-pong", b =>
        {
            (history, _) = b.DeclareHistoryTexture("probe-history", desc);
            probesA = b.DeclareTransientTexture("GiProbesA", desc);
            b.CopyTexture(history, probesA);
        }, c => aHandles[c.FrameIndex] = c.GetTexture(probesA)));
        graph.AddPass(new Pass("probe-ping-pong-next", b =>
        {
            history = b.FindTexture("probe-history");
            probesB = b.DeclareTransientTexture("GiProbesB", desc);
            b.CopyTexture(history, probesB);
        }, c => bHandles[c.FrameIndex] = c.GetTexture(probesB)));
        graph.AddPass(new Pass("later-compatible-copy", b =>
        {
            history = b.FindTexture("probe-history");
            laterCompatible = b.DeclareTransientTexture("later-compatible", desc);
            b.CopyTexture(history, laterCompatible);
        }, c => laterHandles[c.FrameIndex] = c.GetTexture(laterCompatible)));

        for (ulong frame = 0; frame < 2; frame++)
        {
            graph.BeginFrame();
            graph.CompileAndExecute(cmd, null!, null!, frame, 0);
        }

        Assert.Equal(aHandles[0], aHandles[1]);
        Assert.Equal(bHandles[0], bHandles[1]);
        Assert.Equal(laterHandles[0], laterHandles[1]);
        Assert.NotEqual(aHandles[0], bHandles[0]);
        Assert.NotEqual(aHandles[0], laterHandles[0]);
        Assert.NotEqual(bHandles[0], laterHandles[0]);
    }

    [Fact]
    public void ReadbackUpgradeSurvivesRepeatedTransientDeclarations()
    {
        using var device = new WebGpuRHIDevice(new() { Bridge = new NullWebGpuBridge() });
        using var graph = new RenderGraph(device);
        var cmd = new RecordingCommands();
        var handles = new List<RHITextureHandle>();
        RenderGraphResourceId motion = default;
        graph.AddPass(new Pass("geometry", b =>
        {
            motion = b.DeclareTransientTexture("motion", Target);
            b.UseTexture(motion, RHIResourceState.RenderTarget);
        }));
        graph.AddPass(new Pass("capture", b =>
        {
            b.RequireTextureUsage(motion, RHITextureUsage.CopySrc);
            b.UseTexture(motion, RHIResourceState.CopySource);
        }, c => handles.Add(c.GetTexture(motion))));
        for (int frame = 0; frame < 2; frame++)
        {
            graph.BeginFrame();
            graph.CompileAndExecute(cmd, null!, null!, 0, 0);
        }
        Assert.Equal(handles[0], handles[1]);
    }

    [Fact]
    public void PerViewAndHistoryTexturesRemainDedicatedAndInspectable()
    {
        using var device = new WebGpuRHIDevice(new() { Bridge = new NullWebGpuBridge() });
        using var graph = new RenderGraph(device);
        var cmd = new RecordingCommands();
        RenderGraphResourceId transient = default;
        RenderGraphResourceId current = default;
        RenderGraphResourceId previous = default;
        var handles = new List<(RHITextureHandle Transient, RHITextureHandle Current, RHITextureHandle Previous)>();
        var desc = new RHITextureDesc(4, 4, RHIFormat.R8G8B8A8_UNorm, RHITextureUsage.RenderTarget);
        graph.AddPass(new Pass("view-history", b =>
        {
            (current, previous) = b.DeclareHistoryTexture("history", desc);
            transient = b.DeclareTransientTexture("view-local", desc);
            b.UseTexture(transient, RHIResourceState.RenderTarget);
        }, c => handles.Add((c.GetTexture(transient), c.GetTexture(current), c.GetTexture(previous)))));

        graph.BeginFrame();
        for (int view = 0; view < 2; view++)
        {
            graph.CompileAndExecuteScoped(cmd, null!, null!, 0, 0, RenderPassScope.PerView, view,
                4, 4, 4, 4, 4, 4, uint.MaxValue);
        }

        Assert.NotEqual(handles[0].Transient, handles[1].Transient);
        Assert.NotEqual(handles[0].Current, handles[0].Previous);
        Assert.NotEqual(handles[1].Current, handles[1].Previous);
        Assert.Equal(2, graph.LastFrameTransientMemory.PhysicalTextureCount);
        Assert.Equal(6, graph.LastFrameResourceLifetimes.Length);
        Assert.All(graph.LastFrameResourceLifetimes.ToArray().Where(resource => resource.IsHistory),
            resource => Assert.False(resource.IsAliased));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void Recording_RejectsInvalidIndicesWhileLookupReturnsInvalid(int invalid)
    {
        using var device = new WebGpuRHIDevice(new() { Bridge = new NullWebGpuBridge() });
        using var graph = new RenderGraph(device);
        graph.AddPass(new Pass("test"));
        graph.BeginFrame();
        graph.ImportExternalTexture("valid", new(1), RHIResourceState.Common);
        Assert.False(graph.GetTextureHandle(new(invalid)).IsValid);
        Assert.Throws<ArgumentOutOfRangeException>(() => graph.RecordUsage(0, invalid, RHIResourceState.Common));
        Assert.Throws<ArgumentOutOfRangeException>(() => graph.RecordUsage(invalid, 0, RHIResourceState.Common));
        Assert.Throws<ArgumentOutOfRangeException>(() => graph.RecordCopy(0, invalid, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => graph.RecordCopy(0, 0, invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => graph.RecordCopy(invalid, 0, 0));
    }

    private sealed class Pass(
        string name,
        Action<RenderGraphBuilder>? setup = null,
        Action<RenderGraphContext>? execute = null,
        RenderPassScope scope = RenderPassScope.PerView) : IRenderPass
    {
        public string Name => name;
        public RenderPassStage Stage => RenderPassStage.Geometry;
        public RenderPassScope Scope => scope;
        public void Setup(RenderGraphBuilder builder) => setup?.Invoke(builder);
        public void Execute(RenderGraphContext context) => execute?.Invoke(context);
    }

    private sealed class RecordingCommands : IRHICommandList
    {
        public List<RHIResourceBarrier> Barriers { get; } = [];
        public List<int> BatchSizes { get; } = [];
        public List<(uint Source, uint Destination)> Copies { get; } = [];
        public List<RHITextureHandle> ColorClears { get; } = [];
        public List<RHITextureHandle> DepthClears { get; } = [];
        public void ResourceBarrier(ReadOnlySpan<RHIResourceBarrier> barriers)
        {
            BatchSizes.Add(barriers.Length);
            foreach (var barrier in barriers)
            {
                Barriers.Add(barrier);
            }
        }
        public void CopyTexture(RHITextureHandle dst, RHITextureHandle src) => Copies.Add((src.Value, dst.Value));
        public RHIQueueType QueueType => RHIQueueType.Graphics;
        public void BeginProfileScope(string name) { }
        public void EndProfileScope() { }
        public void SetRenderTargets(ReadOnlySpan<RHITextureHandle> colorTargets, RHITextureHandle depthTarget) => throw new NotSupportedException();
        public void ClearRenderTarget(RHITextureHandle target, Color4 color) => ColorClears.Add(target);
        public void ClearDepthStencil(RHITextureHandle target, float depth, byte stencil) => DepthClears.Add(target);
        public void SetViewport(in RHIViewport viewport) => throw new NotSupportedException();
        public void SetScissor(in RHIScissorRect scissor) => throw new NotSupportedException();
        public void SetPipeline(RHIPipelineHandle pipeline) => throw new NotSupportedException();
        public void SetStencilReference(uint reference) => throw new NotSupportedException();
        public void SetBlendConstant(Color4 factor) => throw new NotSupportedException();
        public void SetRootConstants(uint rootSlot, ReadOnlySpan<uint> values) => throw new NotSupportedException();
        public void SetConstantBuffer(uint rootSlot, RHIBufferHandle buffer, ulong offsetBytes) => throw new NotSupportedException();
        public void SetShaderResourceBuffer(uint rootSlot, RHIBufferHandle buffer, ulong offsetBytes) => throw new NotSupportedException();
        public void SetUnorderedAccessBuffer(uint rootSlot, RHIBufferHandle buffer, ulong offsetBytes) => throw new NotSupportedException();
        public void SetTexture(uint slot, RHITextureHandle texture) => throw new NotSupportedException();
        public void SetVertexBuffer(uint slot, RHIBufferHandle buffer, uint strideBytes, uint offsetBytes) => throw new NotSupportedException();
        public void SetIndexBuffer(RHIBufferHandle buffer, RHIFormat format, uint offsetBytes) => throw new NotSupportedException();
        public void DrawIndexedInstanced(uint indexCount, uint instanceCount, uint startIndex, int baseVertex, uint startInstance) => throw new NotSupportedException();
        public void DrawInstanced(uint vertexCount, uint instanceCount, uint startVertex, uint startInstance) => throw new NotSupportedException();
        public void DrawIndexedIndirect(RHIBufferHandle argsBuffer, uint maxCommandCount, uint argsOffsetBytes) => throw new NotSupportedException();
        public void DrawIndirect(RHIBufferHandle argsBuffer, uint maxCommandCount, uint argsOffsetBytes) => throw new NotSupportedException();
        public void Dispatch(uint groupCountX, uint groupCountY, uint groupCountZ) => throw new NotSupportedException();
        public void DispatchIndirect(RHIBufferHandle argsBuffer, uint argsOffsetBytes) => throw new NotSupportedException();
        public void CopyBuffer(RHIBufferHandle dst, ulong dstOffset, RHIBufferHandle src, ulong srcOffset, ulong sizeBytes) => throw new NotSupportedException();
        public void CopyTextureRegion(RHITextureHandle dst, uint dstX, uint dstY, RHITextureHandle src, uint srcX, uint srcY, uint width, uint height) => throw new NotSupportedException();
    }
}
