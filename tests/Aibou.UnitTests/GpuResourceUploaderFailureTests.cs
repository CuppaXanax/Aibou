using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Core.Memory;
using Aibou.Rendering;
using Aibou.Rhi;
using Aibou.Rhi.WebGpu;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class GpuResourceUploaderFailureTests
{
    [Fact]
    public void FailedMeshReplacementKeepsOldCacheAndRetriesFailedCandidateCleanup()
    {
        var bridge = new FailingBridge();
        using var device = CreateDevice(bridge);
        var content = new MutableContentManager { MeshVersion = 1 };
        var uploader = new GpuResourceUploader(device, content);
        uploader.Initialize();

        Assert.True(uploader.EnsureMeshUploaded(11, CreateMesh(3)));
        GpuMeshRecord old = uploader.MeshCache[11];
        long oldResidentBytes = uploader.ResidentBytes;
        long oldResidentResources = uploader.ResidentResources;

        content.MeshVersion = 2;
        bridge.BufferCreatesUntilFailure = 2;
        bridge.FailNextBufferDestroy = true;
        Assert.Throws<AggregateException>(() => uploader.EnsureMeshUploaded(11, CreateMesh(4)));

        Assert.Equal(old.VertexBuffer, uploader.MeshCache[11].VertexBuffer);
        Assert.Equal(oldResidentBytes + 4L * System.Runtime.CompilerServices.Unsafe.SizeOf<AibouVertex>(),
            uploader.ResidentBytes);
        Assert.Equal(oldResidentResources + 1, uploader.ResidentResources);

        uploader.Dispose();
        Assert.Equal(0, uploader.ResidentBytes);
        Assert.Equal(0, uploader.ResidentResources);
        Assert.All(bridge.BufferDestroyAttempts, pair => Assert.InRange(pair.Value, 1, 2));
    }

    [Fact]
    public void ReloadCountsOlderTextureVariantsUntilTheyAreReplaced()
    {
        using var device = CreateDevice(new FailingBridge());
        var content = new MutableContentManager
        {
            TextureVersion = 1,
            Texture = new AibouTexture { Width = 2, Height = 2, RgbaPixels = new byte[16] }
        };
        using var uploader = new GpuResourceUploader(device, content);
        uploader.Initialize();
        var handle = new AssetHandle<AibouTexture>(7);
        uploader.EnsureTextureUploaded(handle, generateMips: false);
        uploader.EnsureTextureUploaded(handle, generateMips: true);
        Assert.Equal(36, content.GpuResidentBytes);

        content.TextureVersion++;
        content.Texture = new AibouTexture { Width = 4, Height = 4, RgbaPixels = new byte[64] };
        uploader.EnsureTextureUploaded(handle, generateMips: false);
        Assert.Equal(64 + 20, content.GpuResidentBytes);
        uploader.EnsureTextureUploaded(handle, generateMips: true);
        Assert.Equal(64 + 84, content.GpuResidentBytes);
    }

    [Fact]
    public void FailedOldTextureReleasePublishesNewHandleAndDoesNotDoubleDecrementResidency()
    {
        var bridge = new FailingBridge();
        using var device = CreateDevice(bridge);
        var content = new MutableContentManager
        {
            TextureVersion = 1,
            Texture = new AibouTexture { Width = 2, Height = 2, RgbaPixels = new byte[16] }
        };
        var uploader = new GpuResourceUploader(device, content);
        uploader.Initialize();
        var handle = new AssetHandle<AibouTexture>(7);
        RhiTextureHandle oldHandle = uploader.EnsureTextureUploaded(handle, generateMips: false);
        long originalBytes = uploader.ResidentBytes;
        long originalResources = uploader.ResidentResources;

        content.TextureVersion = 2;
        bridge.FailTextureDestroyHandles.Add(oldHandle.Value);
        Assert.Throws<AggregateException>(() => uploader.EnsureTextureUploaded(handle, generateMips: false));

        Assert.True(uploader.TryGetTextureHandle((handle.Id, false, content.Texture!.IsSrgb), out RhiTextureHandle replacement));
        Assert.NotEqual(oldHandle, replacement);
        Assert.Equal(originalBytes + 16, uploader.ResidentBytes);
        Assert.Equal(originalResources + 1, uploader.ResidentResources);
        Assert.Equal(replacement, uploader.EnsureTextureUploaded(handle, generateMips: false));

        uploader.Dispose();
        Assert.Equal(0, uploader.ResidentBytes);
        Assert.Equal(0, uploader.ResidentResources);
        Assert.Equal(2, bridge.TextureDestroyAttempts[oldHandle.Value]);
        Assert.Equal(1, bridge.TextureDestroyAttempts[replacement.Value]);
    }

    [Fact]
    public void InitializationFailureDisposesRendererMetricsAndPartialResources()
    {
        var bridge = new FailingBridge();
        using var device = CreateDevice(bridge);
        bridge.BufferCreatesUntilFailure = 1;
        using var renderer = new RendererSubsystem(new RendererOptions(), device);
        RendererMetrics metrics = renderer.RendererMetrics;

        Assert.Throws<InvalidOperationException>(() => renderer.Initialize(new EmptyServiceProvider()));

        Assert.True(metrics.IsShutdown);
        Assert.Equal(0, metrics.GpuAssetResidentBytes);
        renderer.Shutdown();
        Assert.True(metrics.IsShutdown);
    }

    [Fact]
    public void WebGpuBudget_ReservesBeforeCreateRollsBackFailureAndReleasesOnDestroy()
    {
        var budgets = new MemoryBudgetTracker();
        budgets.SetPolicy(MemoryDomain.GpuResident, new MemoryBudgetPolicy(0, 1024));
        budgets.SetPolicy(MemoryDomain.GpuUpload, new MemoryBudgetPolicy(0, 2 * 1024 * 1024 + 256));
        var bridge = new FailingBridge();
        using var device = new WebGpuRhiDevice(new WebGpuRhiOptions
        {
            InitialWidth = 1,
            InitialHeight = 1,
            Bridge = bridge
        }, budgets);

        MemoryDomainStats before = budgets.GetStats(MemoryDomain.GpuResident);
        Assert.Equal(4, before.CurrentBytes);

        bridge.BufferCreatesUntilFailure = 1;
        Assert.Throws<InvalidOperationException>(() =>
            device.CreateBuffer(new RhiBufferDesc(128, RhiBufferUsage.Vertex)));
        Assert.Equal(before.CurrentBytes, budgets.GetStats(MemoryDomain.GpuResident).CurrentBytes);

        RhiBufferHandle handle = device.CreateBuffer(new RhiBufferDesc(128, RhiBufferUsage.Vertex));
        Assert.Equal(before.CurrentBytes + 256, budgets.GetStats(MemoryDomain.GpuResident).CurrentBytes);
        int attemptsBeforeLimit = bridge.BufferCreateAttempts;
        Assert.Throws<InvalidOperationException>(() =>
            device.CreateBuffer(new RhiBufferDesc(1024, RhiBufferUsage.Vertex)));
        Assert.Equal(attemptsBeforeLimit, bridge.BufferCreateAttempts);
        device.DestroyBuffer(handle);
        Assert.Equal(before.CurrentBytes, budgets.GetStats(MemoryDomain.GpuResident).CurrentBytes);

        RhiBufferHandle upload = device.CreateBuffer(new RhiBufferDesc(128, RhiBufferUsage.CopyDst, RhiHeapType.Upload));
        Assert.Equal(2 * 1024 * 1024 + 256, budgets.GetStats(MemoryDomain.GpuUpload).CurrentBytes);
        device.DestroyBuffer(upload);
        Assert.Equal(2 * 1024 * 1024, budgets.GetStats(MemoryDomain.GpuUpload).CurrentBytes);

        RhiTextureHandle texture = device.CreateTexture(new RhiTextureDesc(
            2, 2, RhiFormat.R8_UNorm, RhiTextureUsage.ShaderResource, MipLevels: 2));
        Assert.Equal(before.CurrentBytes + 5, budgets.GetStats(MemoryDomain.GpuResident).CurrentBytes);
        device.DestroyTexture(texture);
        Assert.Equal(before.CurrentBytes, budgets.GetStats(MemoryDomain.GpuResident).CurrentBytes);
    }

    [Fact]
    public void WebGpuBudgetRejectsStartupAndResizeWithoutLeakingReservations()
    {
        var budgets = new MemoryBudgetTracker();
        budgets.SetPolicy(MemoryDomain.GpuResident, new MemoryBudgetPolicy(0, 64));
        Assert.Throws<InvalidOperationException>(() =>
        {
            using var rejected = new WebGpuRhiDevice(new WebGpuRhiOptions { Bridge = new NullWebGpuBridge() }, budgets);
        });
        Assert.Equal(0, budgets.GetStats(MemoryDomain.GpuUpload).CurrentBytes);

        using var device = new WebGpuRhiDevice(new WebGpuRhiOptions { Bridge = new NullWebGpuBridge(), InitialWidth = 2, InitialHeight = 2 }, budgets);
        device.ResizeSwapChain(4, 4);
        Assert.Equal(64, budgets.GetStats(MemoryDomain.GpuResident).CurrentBytes);
        Assert.Throws<InvalidOperationException>(() => device.ResizeSwapChain(5, 4));
        Assert.Equal(64, budgets.GetStats(MemoryDomain.GpuResident).CurrentBytes);
        device.ResizeSwapChain(1, 1);
        Assert.Equal(4, budgets.GetStats(MemoryDomain.GpuResident).CurrentBytes);
    }

    private static WebGpuRhiDevice CreateDevice(FailingBridge bridge) => new(new WebGpuRhiOptions
    {
        InitialWidth = 32,
        InitialHeight = 32,
        Bridge = bridge
    });

    private static AibouMesh CreateMesh(int vertexCount)
    {
        var vertices = new AibouVertex[vertexCount];
        uint[] indices = vertexCount > 3 ? [0, 1, 2, 0, 2, 3] : [0, 1, 2];
        return new AibouMesh { Vertices = vertices, Indices = indices };
    }

    private sealed class EmptyServiceProvider : IAibouServiceProvider
    {
        public T GetRequiredService<T>() where T : class => throw new InvalidOperationException();
        public T? GetService<T>() where T : class => null;
        public IReadOnlyList<T> GetServices<T>() where T : class => [];
    }

    private sealed class MutableContentManager : IContentManager
    {
        public uint MeshVersion { get; set; }
        public uint TextureVersion { get; set; }
        public AibouTexture? Texture { get; set; }
        public long LoadRequestCount => 0;
        public long SharedLoadCount => 0;
        public long CancelledLoadWaiterCount => 0;
        public long FailedLoadCount => 0;
        public long EvictedAssetCount => 0;
        public long EvictedBytes => 0;
        public int LoadedModelCount => 0;
        public int PendingUploadCount => 0;
        public long DroppedUploadCount => 0;
        public long RecoveredUploadCount => 0;
        public long GpuResidentBytes { get; private set; }
        public long PendingUploadBytes => 0;
        public int LoadQueueDepth => 0;
        public TimeSpan TotalLoadQueueWait => default;
        public long LoadQueueWaitCount => 0;
        public long LoadQueueSaturationCount => 0;
        public long CpuResidentBytes => 0;
        public long CacheHitCount => 0;
        public long CacheBudgetWarningCount => 0;
        public long CacheBudgetRejectionCount => 0;
        public bool Retain<T>(AssetHandle<T> handle) => throw new NotSupportedException();
        public bool Release<T>(AssetHandle<T> handle) => throw new NotSupportedException();
        public bool ReportGpuResidency(GpuUploadTicket ticket, long byteCount, bool isResident)
        {
            GpuResidentBytes = isResident ? byteCount : 0;
            return true;
        }
        public Task<AssetHandle<AibouModel>> LoadModelAsync(string uri, ContentLoadPriority priority, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AssetHandle<AibouTexture>> LoadTextureAsync(string uri, ContentLoadPriority priority, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AssetHandle<AibouMaterial>> LoadMaterialAsync(string uri, ContentLoadPriority priority, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<AssetHandle<AibouModel>> LoadModelAsync(string uri, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AssetHandle<AibouMaterial>> LoadMaterialAsync(string uri, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AssetHandle<AibouTexture>> LoadTextureAsync(string uri, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public bool TryGetModel(AssetHandle<AibouModel> handle, out AibouModel? model)
        {
            model = null;
            return false;
        }
        public bool TryGetMesh(AssetHandle<AibouMesh> handle, out AibouMesh? mesh)
        {
            mesh = null;
            return false;
        }
        public bool TryGetMaterial(AssetHandle<AibouMaterial> handle, out AibouMaterial? material)
        {
            material = null;
            return false;
        }
        public bool TryGetMaterialFallback(AssetHandle<AibouMaterial> handle, out MaterialFallbackParameters parameters)
        {
            parameters = default;
            return false;
        }
        public bool TryGetTexture(AssetHandle<AibouTexture> handle, out AibouTexture? texture)
        {
            texture = Texture;
            return texture is not null;
        }
        public bool TryGetSkeleton(AssetHandle<AibouSkeleton> handle, out AibouSkeleton? skeleton)
        {
            skeleton = null;
            return false;
        }
        public bool TryGetAnimationClip(AssetHandle<AibouAnimationClip> handle, out AibouAnimationClip? clip)
        {
            clip = null;
            return false;
        }
        public uint GetMeshVersion(AssetHandle<AibouMesh> handle) => MeshVersion;
        public uint GetTextureVersion(AssetHandle<AibouTexture> handle) => TextureVersion;
        public uint GetMaterialVersion(AssetHandle<AibouMaterial> handle) => 0;
        public uint GetModelVersion(AssetHandle<AibouModel> handle) => 0;
        public Task<bool> ReloadAsync(string uri, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ReloadFromBytesAsync(string uri, ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public int CommitReloads(Action<Aibou.Core.Reload.AssetChange>? onChange = null) => 0;
        public AssetHandle<AibouMesh> RegisterMesh(AibouMesh mesh) => throw new NotSupportedException();
        public AssetHandle<AibouMaterial> RegisterMaterial(AibouMaterial material) => throw new NotSupportedException();
        public AssetHandle<AibouTexture> RegisterTexture(AibouTexture texture) => throw new NotSupportedException();
        public bool TryDequeueUpload(out GpuUploadTicket ticket)
        {
            ticket = default;
            return false;
        }
        public int EvictUnused(long targetBytesToFree) => 0;
    }

    private sealed class FailingBridge : IWebGpuNativeBridge
    {
        private readonly NullWebGpuBridge _inner = new();
        internal int BufferCreatesUntilFailure { get; set; }
        internal int BufferCreateAttempts { get; private set; }
        internal bool FailNextBufferDestroy { get; set; }
        internal HashSet<uint> FailTextureDestroyHandles { get; } = [];
        internal Dictionary<uint, int> BufferDestroyAttempts { get; } = [];
        internal Dictionary<uint, int> TextureDestroyAttempts { get; } = [];
        public string AdapterName => _inner.AdapterName;
        public bool IsSoftwareAdapter => _inner.IsSoftwareAdapter;
        public RhiFormat PreferredCanvasFormat => _inner.PreferredCanvasFormat;

        public void CreateBuffer(uint handle, in RhiBufferDesc desc)
        {
            BufferCreateAttempts++;
            if (BufferCreatesUntilFailure > 0 && --BufferCreatesUntilFailure == 0)
            {
                throw new InvalidOperationException("Injected buffer creation failure.");
            }

            _inner.CreateBuffer(handle, in desc);
        }

        public void DestroyBuffer(uint handle)
        {
            BufferDestroyAttempts[handle] = BufferDestroyAttempts.GetValueOrDefault(handle) + 1;
            if (FailNextBufferDestroy)
            {
                FailNextBufferDestroy = false;
                throw new InvalidOperationException("Injected buffer cleanup failure.");
            }
            _inner.DestroyBuffer(handle);
        }

        public void WriteBuffer(uint handle, ReadOnlySpan<byte> data, ulong dstOffsetBytes) => _inner.WriteBuffer(handle, data, dstOffsetBytes);
        public void CreateTexture(uint handle, in RhiTextureDesc desc) => _inner.CreateTexture(handle, in desc);

        public void DestroyTexture(uint handle)
        {
            TextureDestroyAttempts[handle] = TextureDestroyAttempts.GetValueOrDefault(handle) + 1;
            if (FailTextureDestroyHandles.Remove(handle))
            {
                throw new InvalidOperationException("Injected texture cleanup failure.");
            }

            _inner.DestroyTexture(handle);
        }

        public void WriteTexture2D(uint handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height) => _inner.WriteTexture2D(handle, rgbaPixels, width, height);
        public void WriteTextureRegion2D(uint handle, ReadOnlySpan<byte> rgbaPixels, uint x, uint y, uint width, uint height, uint sourceRowStrideBytes = 0) =>
            _inner.WriteTextureRegion2D(handle, rgbaPixels, x, y, width, height, sourceRowStrideBytes);
        public void WriteTextureMip(uint handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel) =>
            _inner.WriteTextureMip(handle, rgbaPixels, width, height, mipLevel);
        public void CreateGraphicsPipeline(uint handle, RhiGraphicsPipelineDesc desc) => _inner.CreateGraphicsPipeline(handle, desc);
        public void CreateComputePipeline(uint handle, RhiComputePipelineDesc desc) => _inner.CreateComputePipeline(handle, desc);
        public void DestroyPipeline(uint handle) => _inner.DestroyPipeline(handle);
        public void ConfigureSurface(string canvasId, uint width, uint height) => _inner.ConfigureSurface(canvasId, width, height);
        public void BeginFrame() => _inner.BeginFrame();
        public void SubmitCommandStream(ReadOnlySpan<byte> commandStream) => _inner.SubmitCommandStream(commandStream);
        public void SubmitAndPresent() => _inner.SubmitAndPresent();
        public void Dispose() => _inner.Dispose();
    }
}
