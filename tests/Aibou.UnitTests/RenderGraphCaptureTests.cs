using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.RenderGraph;
using Aibou.RHI;
using Xunit;

namespace Aibou.UnitTests;

public sealed class RenderGraphCaptureTests
{
    [Fact]
    public void CaptureDiagnostics_FlagSlowPassesAndUnusedTransientsWithNextSteps()
    {
        RenderGraphCapture capture = CreateCapture(
            passName: "ExpensivePass",
            cpuMs: 12,
            gpuMs: 10,
            resourceName: "ColorTarget");

        Assert.Contains(capture.Diagnostics, diagnostic => diagnostic.Code == "RG001" &&
            diagnostic.Message.Contains("UnusedScratch", StringComparison.Ordinal) &&
            diagnostic.Recommendation.Contains("connect the texture", StringComparison.Ordinal));
        Assert.Contains(capture.Diagnostics, diagnostic => diagnostic.Code == "RG002" &&
            diagnostic.PassName == "ExpensivePass");
        Assert.Contains(capture.Diagnostics, diagnostic => diagnostic.Code == "RG003" &&
            diagnostic.PassName == "ExpensivePass");
        Assert.DoesNotContain(capture.Diagnostics, diagnostic => diagnostic.Code == "RG004");
    }

    [Fact]
    public void HtmlReport_ProvidesAccessibleTimelinesAndEscapesGraphNames()
    {
        RenderGraphCapture capture = CreateCapture(
            passName: "<script>alert(1)</script>",
            cpuMs: 1,
            gpuMs: 1,
            resourceName: "Color & Depth");

        string report = capture.ToHtml();

        Assert.Contains("role=\"img\"", report);
        Assert.Contains("<caption>", report);
        Assert.Contains("Resource lifetimes", report);
        Assert.Contains("Resource lifetime timeline", report);
        Assert.Contains("Pass/resource edges", report);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", report);
        Assert.DoesNotContain("<script>alert(1)</script>", report);
        Assert.Contains("Color &amp; Depth", report);
    }

    [Fact]
    public void ParallelGraphicsAndAsyncCompute_RecordPerQueueScopesAndMapRealTimings()
    {
        using var device = new TimingFakeRHIDevice(
            supportsParallelCommandRecording: true,
            supportsAsyncCompute: true,
            supportsGraphicsTimestamps: true,
            supportsComputeTimestamps: true);
        using var graph = new RenderGraph(device);
        var scene = new RenderScene();
        using var renderer = new RendererSubsystem(new RendererOptions { Width = 64, Height = 64 }, device);

        graph.AddPass(new ParallelGraphicsTimingPass("ParallelGfxA", order: 0));
        graph.AddPass(new ParallelGraphicsTimingPass("ParallelGfxB", order: 1));
        graph.AddPass(new PairedAsyncComputeTimingPass("PairedCompute", order: 2));
        graph.AddPass(new PairedGraphicsTimingPass("PairedGfx", order: 3));
        graph.AddPass(new SequentialAsyncComputeTimingPass("SeqCompute", order: 4));

        // Frame 1: no completed GPU frame yet -> HasGpuTiming must be false (no fake numbers)
        ExecuteGraphFrame(device, graph, scene, renderer, frameIndex: 1);
        Assert.True(graph.LastFrameParallelPassCount >= 4);
        foreach (RenderPassProfileEntry entry in graph.LastPassProfiles)
        {
            Assert.False(entry.HasGpuTiming);
            Assert.Equal(0, entry.GpuStartMs);
            Assert.Equal(0, entry.GpuDurationMs);
        }

        // Frame 2: completed timings from frame 1 are now available on both queues
        ExecuteGraphFrame(device, graph, scene, renderer, frameIndex: 2);
        RenderGraphCapture capture = graph.Capture(device.BackendName, 1.5, device.LastGpuFrameTimeMs, 8, 8);

        Assert.Equal(5, capture.Passes.Count);
        RenderGraphPassCapture gfxA = Assert.Single(capture.Passes, p => p.Name == "ParallelGfxA");
        RenderGraphPassCapture gfxB = Assert.Single(capture.Passes, p => p.Name == "ParallelGfxB");
        RenderGraphPassCapture pairedCompute = Assert.Single(capture.Passes, p => p.Name == "PairedCompute");
        RenderGraphPassCapture pairedGfx = Assert.Single(capture.Passes, p => p.Name == "PairedGfx");
        RenderGraphPassCapture seqCompute = Assert.Single(capture.Passes, p => p.Name == "SeqCompute");

        Assert.Equal(RHIQueueType.Graphics, gfxA.Queue);
        Assert.True(gfxA.HasGpuTiming);
        Assert.True(gfxA.GpuDurationMs > 0);

        Assert.Equal(RHIQueueType.Graphics, gfxB.Queue);
        Assert.True(gfxB.HasGpuTiming);
        Assert.True(gfxB.GpuDurationMs > 0);

        Assert.Equal(RHIQueueType.Compute, pairedCompute.Queue);
        Assert.True(pairedCompute.HasGpuTiming);
        Assert.True(pairedCompute.GpuDurationMs > 0);

        Assert.Equal(RHIQueueType.Graphics, pairedGfx.Queue);
        Assert.True(pairedGfx.HasGpuTiming);
        Assert.True(pairedGfx.GpuDurationMs > 0);

        Assert.Equal(RHIQueueType.Compute, seqCompute.Queue);
        Assert.True(seqCompute.HasGpuTiming);
        Assert.True(seqCompute.GpuDurationMs > 0);
        Assert.DoesNotContain(capture.Diagnostics, d => d.Code == "RG004");
    }

    [Fact]
    public void UnavailableComputeTimestamps_ReportsNoFakeNumbersAndRendersDashInHtml()
    {
        using var device = new TimingFakeRHIDevice(
            supportsParallelCommandRecording: true,
            supportsAsyncCompute: true,
            supportsGraphicsTimestamps: true,
            supportsComputeTimestamps: false);
        using var graph = new RenderGraph(device);
        var scene = new RenderScene();
        using var renderer = new RendererSubsystem(new RendererOptions { Width = 64, Height = 64 }, device);

        graph.AddPass(new ParallelGraphicsTimingPass("GfxOnlyA", order: 0));
        graph.AddPass(new SequentialAsyncComputeTimingPass("ComputeNoTs", order: 1));

        ExecuteGraphFrame(device, graph, scene, renderer, frameIndex: 1);
        ExecuteGraphFrame(device, graph, scene, renderer, frameIndex: 2);
        RenderGraphCapture capture = graph.Capture(device.BackendName, 1.0, device.LastGpuFrameTimeMs, 8, 8);

        RenderGraphPassCapture gfx = Assert.Single(capture.Passes, p => p.Name == "GfxOnlyA");
        RenderGraphPassCapture cmp = Assert.Single(capture.Passes, p => p.Name == "ComputeNoTs");

        Assert.True(gfx.HasGpuTiming);
        Assert.True(gfx.GpuDurationMs > 0);
        Assert.False(cmp.HasGpuTiming);
        Assert.Equal(0, cmp.GpuStartMs);
        Assert.Equal(0, cmp.GpuDurationMs);

        string html = capture.ToHtml();
        Assert.Contains("—", html);
    }

    [Fact]
    public void UnavailableAllTimestamps_EmitsRg004AndRendersDash()
    {
        RenderGraphCapture capture = CreateCapture(
            passName: "NoTimingPass",
            cpuMs: 2,
            gpuMs: 0,
            resourceName: "ColorTarget",
            hasGpuTiming: false);

        Assert.Contains(capture.Diagnostics, d => d.Code == "RG004");
        Assert.DoesNotContain(capture.Diagnostics, d => d.Code == "RG003");
        string html = capture.ToHtml();
        Assert.Contains("—", html);
    }

    private static void ExecuteGraphFrame(
        TimingFakeRHIDevice device,
        RenderGraph graph,
        RenderScene scene,
        RendererSubsystem renderer,
        ulong frameIndex)
    {
        device.BeginFrame();
        graph.BeginFrame();
        IRHICommandList cmd = device.AcquireCommandList(RHIQueueType.Graphics);
        graph.CompileAndExecuteForRenderer(cmd, scene, renderer, frameIndex, frameIndex * 0.016);
        device.Submit(graph.LastCommandList);
        device.EndFrame();
    }

    [Fact]
    public void ResourceInspection_ExposesActualPixelsAndEscapesNamesInPreview()
    {
        RenderGraphResourceInspection inspection = RenderGraphResourceInspection.Texture(
            "<script>texture</script>",
            17,
            2,
            1,
            RHIFormat.R8G8B8A8_UNorm,
            [10, 20, 30, 40, 50, 60, 70, 80]);

        Assert.True(inspection.Succeeded);
        Assert.Equal(new RenderGraphRgba8Pixel(50, 60, 70, 80), inspection.GetTexturePixel(1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => inspection.GetTexturePixel(2, 0));
        string report = inspection.ToHtml();
        Assert.Contains("&lt;script&gt;texture&lt;/script&gt;", report);
        Assert.DoesNotContain("<script>texture</script>", report);
        Assert.Contains(Convert.ToBase64String(inspection.Data.Span), report);
    }

    [Fact]
    public void Rgba16FloatInspection_PreservesHalfValuesAndProvidesToneMappedPreview()
    {
        RenderGraphResourceInspection inspection = RenderGraphResourceInspection.Rgba16FloatTexture(
            "HdrIntermediate",
            19,
            1,
            1,
            [(Half)1.5f, (Half)(-0.5f), (Half)2f, (Half)0.25f]);

        Assert.Equal(new RenderGraphRgba16FloatPixel((Half)1.5f, (Half)(-0.5f), (Half)2f, (Half)0.25f),
            inspection.GetTexturePixelRgba16Float(0, 0));
        Assert.Throws<InvalidOperationException>(() => inspection.GetTexturePixel(0, 0));
        string report = inspection.ToHtml();
        Assert.Contains("Reinhard tone mapping", report);
        Assert.Contains("RGBA16F", report);
        Assert.Contains("const hb=atob(", report);
    }

    private static RenderGraphCapture CreateCapture(
        string passName,
        double cpuMs,
        double gpuMs,
        string resourceName,
        bool hasGpuTiming = true)
    {
        var description = new RHITextureDesc(
            16, 8, RHIFormat.R8G8B8A8_UNorm,
            RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource);
        var pass = new RenderGraphPassCapture(
            0, passName, -1, RenderPassStage.Geometry, 0, RenderPassScope.PerView,
            RHIQueueType.Graphics, 0, cpuMs, 0, gpuMs, hasGpuTiming);
        var resource = new RenderGraphResourceCapture(
            0, resourceName, -1, description, 0, 0, 1, 512, false, false, false);
        var unused = new RenderGraphResourceCapture(
            1, "UnusedScratch", -1, description, -1, -1, 2, 512, false, false, false);
        var usage = new RenderGraphUsageCapture(
            0, passName, -1, 0, resourceName, RHIResourceState.RenderTarget);
        return new RenderGraphCapture(
            "Test backend",
            42,
            DateTimeOffset.UnixEpoch,
            16.6,
            12.3,
            8,
            8,
            new RenderGraphCost(1, 2, 1, 0, 1),
            new RenderGraphTransientMemory(1024, 512, 1024, 2),
            [pass],
            [resource, unused],
            [usage],
            []);
    }

    private sealed class ParallelGraphicsTimingPass(string name, int order) : IRenderPass
    {
        private RenderGraphResourceId _target;
        public string Name => name;
        public RenderPassStage Stage => RenderPassStage.Geometry;
        public int Order => order;
        public bool CanRecordConcurrently => true;

        public void Setup(RenderGraphBuilder builder)
        {
            _target = builder.DeclareTransientTexture(name + "_RT", new RHITextureDesc(
                16u + (uint)order, 16, RHIFormat.R8G8B8A8_UNorm, RHITextureUsage.RenderTarget));
            builder.UseTexture(_target, RHIResourceState.RenderTarget);
        }

        public void Execute(RenderGraphContext context)
        {
            context.CommandList.ClearRenderTarget(context.GetTexture(_target), Color4.Black);
        }
    }

    private sealed class PairedAsyncComputeTimingPass(string name, int order) :
        IRenderPass, IAsyncComputeRenderPass, IAsyncComputeIndependentPass
    {
        public string Name => name;
        public RenderPassStage Stage => RenderPassStage.Geometry;
        public int Order => order;
        public bool CanRecordConcurrently => true;
        public bool RunsOnAsyncCompute => true;
        public void Setup(RenderGraphBuilder builder) { }
        public void Execute(RenderGraphContext context) => context.CommandList.Dispatch(1, 1, 1);
    }

    private sealed class PairedGraphicsTimingPass(string name, int order) :
        IRenderPass, IAsyncComputeIndependentPass
    {
        private RenderGraphResourceId _target;
        public string Name => name;
        public RenderPassStage Stage => RenderPassStage.Geometry;
        public int Order => order;
        public bool CanRecordConcurrently => true;

        public void Setup(RenderGraphBuilder builder)
        {
            _target = builder.DeclareTransientTexture(name + "_RT", new RHITextureDesc(
                16, 16, RHIFormat.R8G8B8A8_UNorm, RHITextureUsage.RenderTarget));
            builder.UseTexture(_target, RHIResourceState.RenderTarget);
        }

        public void Execute(RenderGraphContext context) =>
            context.CommandList.ClearRenderTarget(context.GetTexture(_target), Color4.Black);
    }

    private sealed class SequentialAsyncComputeTimingPass(string name, int order) :
        IRenderPass, IAsyncComputeRenderPass
    {
        public string Name => name;
        public RenderPassStage Stage => RenderPassStage.Geometry;
        public int Order => order;
        public bool RunsOnAsyncCompute => true;
        public void Setup(RenderGraphBuilder builder) { }
        public void Execute(RenderGraphContext context) => context.CommandList.Dispatch(1, 1, 1);
    }

    private sealed class TimingFakeRHIDevice(
        bool supportsParallelCommandRecording,
        bool supportsAsyncCompute,
        bool supportsGraphicsTimestamps,
        bool supportsComputeTimestamps) : IRHIDevice
    {
        private uint _nextHandle = 1;
        private readonly List<GpuPassTiming> _currentFrameSubmitted = [];
        private GpuPassTiming[] _completedTimings = [];

        public string BackendName => "TimingFake";
        public RHIDeviceCapabilities Capabilities { get; } = new()
        {
            AdapterName = "TimingFake",
            MaxTextureSampleCount = 1,
            MaxColorAttachments = 4,
            SupportsOutOfPassTextureClear = true
        };
        public ulong CurrentFrameIndex { get; private set; }
        public int FrameLatency => 1;
        public bool HasSwapChain => false;
        public RHIFormat BackBufferFormat => RHIFormat.R8G8B8A8_UNorm;
        public double LastGpuFrameTimeMs { get; private set; }
        public double LastFrameFenceWaitMs => 0;
        public ulong LastFrameUploadBytes => 0;
        public int PendingDeferredReleases => 0;
        public bool SupportsParallelCommandRecording => supportsParallelCommandRecording;
        public bool SupportsAsyncCompute => supportsAsyncCompute;

        public bool SupportsTimestamps(RHIQueueType queueType) => queueType switch
        {
            RHIQueueType.Graphics => supportsGraphicsTimestamps,
            RHIQueueType.Compute => supportsComputeTimestamps,
            _ => false
        };

        public ReadOnlySpan<GpuPassTiming> GetLastGpuPassTimings() => _completedTimings;

        public void BeginFrame()
        {
            CurrentFrameIndex++;
            if (_currentFrameSubmitted.Count > 0)
            {
                _completedTimings = [.. _currentFrameSubmitted];
                LastGpuFrameTimeMs = _completedTimings.Max(t => t.StartMs + t.DurationMs);
                _currentFrameSubmitted.Clear();
            }
        }

        public IRHICommandList AcquireCommandList(RHIQueueType queueType = RHIQueueType.Graphics) =>
            new TimingFakeCommandList(queueType);

        public void Submit(IRHICommandList commandList)
        {
            var fake = (TimingFakeCommandList)commandList;
            if (!SupportsTimestamps(fake.QueueType))
            {
                return;
            }

            foreach (string scope in fake.CompletedScopes)
            {
                double start = _currentFrameSubmitted.Count * 0.5;
                double duration = fake.QueueType == RHIQueueType.Compute ? 0.35 : 0.25;
                _currentFrameSubmitted.Add(new GpuPassTiming(scope, fake.QueueType, start, duration));
            }
        }

        public void SynchronizeQueues(RHIQueueType producer, RHIQueueType consumer) { }
        public void EndFrame() { }
        public void WaitIdle() { }
        public RHIBufferHandle CreateBuffer(in RHIBufferDesc desc) => new(_nextHandle++);
        public void DestroyBuffer(RHIBufferHandle handle) { }
        public void UploadBufferData<T>(RHIBufferHandle handle, ReadOnlySpan<T> data, ulong dstOffsetBytes = 0) where T : unmanaged { }
        public RHITextureHandle CreateTexture(in RHITextureDesc desc) => new(_nextHandle++);
        public void DestroyTexture(RHITextureHandle handle) { }
        public void UploadTexture2D(RHITextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height) { }
        public void UploadTextureRegion2D(RHITextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint x, uint y, uint width, uint height, uint sourceRowStrideBytes = 0) { }
        public void UploadTextureMip(RHITextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel) { }
        public RHIPipelineHandle CreateGraphicsPipeline(RHIGraphicsPipelineDesc desc) => new(_nextHandle++);
        public RHIPipelineHandle CreateComputePipeline(RHIComputePipelineDesc desc) => new(_nextHandle++);
        public void DestroyPipeline(RHIPipelineHandle handle) { }
        public BindlessDescriptorIndex GetBindlessIndex(RHIBufferHandle handle) => new(0);
        public BindlessDescriptorIndex GetBindlessIndex(RHITextureHandle handle) => new(0);
        public BindlessDescriptorIndex GetBindlessUavIndex(RHITextureHandle handle) => new(0);
        public void ConfigureSwapChain(nint windowHandle, uint width, uint height) { }
        public void ResizeSwapChain(uint width, uint height) { }
        public RHITextureHandle GetBackBufferTexture() => new(1);
        public void Present(bool vsync = true) { }
        public bool TryReadbackTexture2D(RHITextureHandle texture, Span<byte> destinationRgba, out uint width, out uint height)
        {
            width = 0;
            height = 0;
            return false;
        }
        public void Dispose() { }
    }

    private sealed class TimingFakeCommandList(RHIQueueType queueType) : IRHICommandList
    {
        private readonly Stack<string> _openScopes = [];
        public List<string> CompletedScopes { get; } = [];
        public RHIQueueType QueueType => queueType;

        public void BeginProfileScope(string name) => _openScopes.Push(name);
        public void EndProfileScope()
        {
            if (_openScopes.TryPop(out string? name))
            {
                CompletedScopes.Add(name);
            }
        }
        public void ResourceBarrier(ReadOnlySpan<RHIResourceBarrier> barriers) { }
        public void SetRenderTargets(ReadOnlySpan<RHITextureHandle> colorTargets, RHITextureHandle depthTarget = default) { }
        public void ClearRenderTarget(RHITextureHandle target, Color4 color) { }
        public void ClearDepthStencil(RHITextureHandle target, float depth = 1.0f, byte stencil = 0) { }
        public void SetViewport(in RHIViewport viewport) { }
        public void SetScissor(in RHIScissorRect scissor) { }
        public void SetPipeline(RHIPipelineHandle pipeline) { }
        public void SetStencilReference(uint reference) { }
        public void SetBlendConstant(Color4 factor) { }
        public void SetRootConstants(uint rootSlot, ReadOnlySpan<uint> values) { }
        public void SetConstantBuffer(uint rootSlot, RHIBufferHandle buffer, ulong offsetBytes = 0) { }
        public void SetShaderResourceBuffer(uint rootSlot, RHIBufferHandle buffer, ulong offsetBytes = 0) { }
        public void SetUnorderedAccessBuffer(uint rootSlot, RHIBufferHandle buffer, ulong offsetBytes = 0) { }
        public void SetTexture(uint slot, RHITextureHandle texture) { }
        public void SetVertexBuffer(uint slot, RHIBufferHandle buffer, uint strideBytes, uint offsetBytes = 0) { }
        public void SetIndexBuffer(RHIBufferHandle buffer, RHIFormat format = RHIFormat.R32_UInt, uint offsetBytes = 0) { }
        public void DrawIndexedInstanced(uint indexCount, uint instanceCount = 1, uint startIndex = 0, int baseVertex = 0, uint startInstance = 0) { }
        public void DrawInstanced(uint vertexCount, uint instanceCount = 1, uint startVertex = 0, uint startInstance = 0) { }
        public void DrawIndexedIndirect(RHIBufferHandle argsBuffer, uint maxCommandCount, uint argsOffsetBytes = 0) { }
        public void DrawIndirect(RHIBufferHandle argsBuffer, uint maxCommandCount = 1, uint argsOffsetBytes = 0) { }
        public void Dispatch(uint groupCountX, uint groupCountY, uint groupCountZ) { }
        public void DispatchIndirect(RHIBufferHandle argsBuffer, uint argsOffsetBytes = 0) { }
        public void CopyBuffer(RHIBufferHandle dst, ulong dstOffset, RHIBufferHandle src, ulong srcOffset, ulong sizeBytes) { }
        public void CopyTexture(RHITextureHandle dst, RHITextureHandle src) { }
        public void CopyTextureRegion(RHITextureHandle dst, uint dstX, uint dstY, RHITextureHandle src, uint srcX, uint srcY, uint width, uint height) { }
    }
}
