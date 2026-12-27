using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Deformation;
using Aibou.Core.Memory;
using Aibou.Rendering;
using Aibou.Rendering.Passes;
using Aibou.Rendering.RenderGraph;
using Aibou.RHI;
using Xunit;

namespace Aibou.UnitTests;

public sealed class RayTracingSceneCacheTests
{
    [Fact]
    public void AnimatedInstancesUseSeparatePosedBlasAndRefitWhenPoseChanges()
    {
        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        using var device = new RayTracingTestDevice();
        var provider = new TestDeformationProvider();
        using var renderer = new RendererSubsystem(
            new RendererOptions { UseDefault3DPasses = true, MaxSceneInstances = 4 },
            device,
            content: content,
            deformationProvider: provider);
        renderer.Uploader.Initialize();

        AibouMesh mesh = CreateSkinnedMesh();
        AssetHandle<AibouMesh> meshHandle = content.RegisterMesh(mesh);
        Assert.True(renderer.Uploader.EnsureMeshUploaded(meshHandle.Id, mesh));
        renderer.Scene.AddInstance(meshHandle, default, Matrix4x4.Identity, new DeformationHandle(1));
        renderer.Scene.AddInstance(meshHandle, default, Matrix4x4.Identity, new DeformationHandle(2));

        var context = new RenderGraphContext
        {
            Device = device,
            Scene = renderer.Scene,
            Renderer = renderer,
            CommandList = null!,
            FrameIndex = 0
        };
        using var cache = new RayTracingSceneCache(device, maxInstances: 4);

        Assert.True(cache.EnsureUpdated(context));
        Assert.Equal(2, device.BlasBuilds.Count);
        Assert.Equal(2, device.LastTlasInstances.Length);
        Assert.NotEqual(device.BlasBuilds[0].VertexBuffer, device.BlasBuilds[1].VertexBuffer);
        Assert.NotEqual(
            device.VertexUploads[device.BlasBuilds[0].VertexBuffer][0].Position.X,
            device.VertexUploads[device.BlasBuilds[1].VertexBuffer][0].Position.X);
        Assert.Equal(10f, device.VertexUploads[device.BlasBuilds[0].VertexBuffer][0].Position.X);
        Assert.Equal(20f, device.VertexUploads[device.BlasBuilds[1].VertexBuffer][0].Position.X);
        Assert.Empty(device.RefitCalls);

        provider.PoseVersion++;
        context.FrameIndex++;
        Assert.True(cache.EnsureUpdated(context));

        Assert.Equal(2, device.RefitCalls.Count);
        Assert.Equal(
            device.BlasBuilds.Select(build => build.VertexBuffer).OrderBy(handle => handle.Value).ToArray(),
            device.RefitCalls.Select(refit => refit.VertexBuffer).OrderBy(handle => handle.Value).ToArray());
        Assert.All(device.RefitCalls, refit => Assert.Equal(3u, refit.VertexCount));
        Assert.Equal(11f, device.VertexUploads[device.BlasBuilds[0].VertexBuffer][0].Position.X);
        Assert.Equal(21f, device.VertexUploads[device.BlasBuilds[1].VertexBuffer][0].Position.X);

        cache.Dispose();
        Assert.All(device.BlasBuilds, build => Assert.Contains(build.VertexBuffer, device.DestroyedBuffers));
        Assert.All(device.BlasHandles, handle => Assert.Contains(handle, device.DestroyedAccelerationStructures));
    }

    [Fact]
    public void StaticBlasRebuildsOnMeshVersionChangeAndIsReleasedWhenNoLongerUsed()
    {
        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        using var device = new RayTracingTestDevice();
        using var renderer = new RendererSubsystem(
            new RendererOptions { UseDefault3DPasses = true, MaxSceneInstances = 4 },
            device,
            content: content);
        renderer.Uploader.Initialize();

        AibouMesh mesh = CreateStaticMesh();
        AssetHandle<AibouMesh> meshHandle = content.RegisterMesh(mesh);
        Assert.True(renderer.Uploader.EnsureMeshUploaded(meshHandle.Id, mesh));
        uint instanceId = renderer.Scene.AddInstance(meshHandle, default, Matrix4x4.Identity);
        var context = new RenderGraphContext
        {
            Device = device,
            Scene = renderer.Scene,
            Renderer = renderer,
            CommandList = null!,
            FrameIndex = 0
        };
        using var cache = new RayTracingSceneCache(device, maxInstances: 4);
        Assert.True(cache.EnsureUpdated(context));
        RHIAccelerationStructureHandle originalBlas = device.BlasHandles[0];

        GpuMeshRecord gpuMesh = renderer.Uploader.MeshCache[meshHandle.Id];
        gpuMesh.Version++;
        renderer.Uploader.MeshCache[meshHandle.Id] = gpuMesh;
        context.FrameIndex++;
        Assert.True(cache.EnsureUpdated(context));
        Assert.Equal(2, device.BlasBuilds.Count);
        Assert.Contains(originalBlas, device.DestroyedAccelerationStructures);

        Assert.True(renderer.Scene.RemoveInstance(instanceId));
        context.FrameIndex++;
        Assert.False(cache.EnsureUpdated(context));
        Assert.Contains(device.BlasHandles[1], device.DestroyedAccelerationStructures);
    }

    [Fact]
    public void StaticSceneCacheHasNoSteadyStateManagedAllocations()
    {
        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        using var device = new RayTracingTestDevice();
        using var renderer = new RendererSubsystem(
            new RendererOptions { UseDefault3DPasses = true, MaxSceneInstances = 4 },
            device,
            content: content);
        renderer.Uploader.Initialize();

        AibouMesh mesh = CreateStaticMesh();
        AssetHandle<AibouMesh> meshHandle = content.RegisterMesh(mesh);
        Assert.True(renderer.Uploader.EnsureMeshUploaded(meshHandle.Id, mesh));
        renderer.Scene.AddInstance(meshHandle, default, Matrix4x4.Identity);
        var context = new RenderGraphContext
        {
            Device = device,
            Scene = renderer.Scene,
            Renderer = renderer,
            CommandList = null!,
            FrameIndex = 0
        };
        using var cache = new RayTracingSceneCache(device, maxInstances: 4);
        Assert.True(cache.EnsureUpdated(context));

        for (int i = 0; i < 10; i++)
        {
            context.FrameIndex++;
            Assert.True(cache.EnsureUpdated(context));
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            context.FrameIndex++;
            cache.EnsureUpdated(context);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0L, allocated);
    }

    [Fact]
    public void RaySceneTracesFullDetailAndReportsMissingPoses()
    {
        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        using var device = new RayTracingTestDevice();
        using var renderer = new RendererSubsystem(
            new RendererOptions { UseDefault3DPasses = true, MaxSceneInstances = 4 }, device, content: content);
        renderer.Uploader.Initialize();
        var levels = new AibouMesh
        {
            Vertices = [new AibouVertex(), new AibouVertex(), new AibouVertex(), new AibouVertex()],
            Indices = [0, 1, 2, 0, 2, 3, 0, 1, 3],
            Lods = [new MeshLod { IndexCount = 6 }, new MeshLod { LodIndex = 1, IndexOffset = 6, IndexCount = 3 }]
        };
        AibouMesh skinned = CreateSkinnedMesh();
        AssetHandle<AibouMesh> levelsHandle = content.RegisterMesh(levels);
        AssetHandle<AibouMesh> skinnedHandle = content.RegisterMesh(skinned);
        AssetHandle<AibouMesh> missingHandle = content.RegisterMesh(CreateStaticMesh());
        Assert.True(renderer.Uploader.EnsureMeshUploaded(levelsHandle.Id, levels));
        Assert.True(renderer.Uploader.EnsureMeshUploaded(skinnedHandle.Id, skinned));
        renderer.Scene.AddInstance(levelsHandle, default, Matrix4x4.Identity);
        renderer.Scene.AddInstance(skinnedHandle, default, Matrix4x4.Identity, new DeformationHandle(1));
        renderer.Scene.AddInstance(missingHandle, default, Matrix4x4.Identity);
        using var cache = new RayTracingSceneCache(device, maxInstances: 4);
        Assert.True(cache.EnsureUpdated(new RenderGraphContext
        {
            Device = device, Scene = renderer.Scene, Renderer = renderer, CommandList = null!, FrameIndex = 0
        }));

        Assert.Equal([3u, 6u], device.BlasIndexCounts.Order());
        Assert.Equal([0u, 1u], device.LastTlasInstances.Select(instance => instance.InstanceId).Order());
        Assert.Equal(2, cache.Diagnostics.Instances);
        Assert.Equal(3, cache.Diagnostics.Triangles);
        Assert.Equal(1, cache.Diagnostics.RestPoseInstances);
        Assert.Equal(1, cache.Diagnostics.OmittedMeshUnavailable);
        Assert.False(cache.Diagnostics.IsExact);
    }

    private static AibouMesh CreateStaticMesh() => new()
    {
        Vertices = [new AibouVertex(), new AibouVertex(), new AibouVertex()],
        Indices = [0, 1, 2]
    };

    private static AibouMesh CreateSkinnedMesh() => new()
    {
        Vertices =
        [
            new AibouVertex { BoneWeights = new Vector4(1, 0, 0, 0) },
            new AibouVertex { Position = Vector3.UnitX, BoneWeights = new Vector4(1, 0, 0, 0) },
            new AibouVertex { Position = Vector3.UnitY, BoneWeights = new Vector4(1, 0, 0, 0) }
        ],
        Indices = [0, 1, 2]
    };

    private sealed class TestDeformationProvider : IDeformationProvider
    {
        private readonly Matrix4x4[] _currentBones = new Matrix4x4[1];
        public ulong PoseVersion { get; set; }

        public bool TryGetDeformation(DeformationHandle handle, out DeformationFrameData data)
        {
            _currentBones[0] = Matrix4x4.CreateTranslation(handle.Value * 10f + PoseVersion, 0f, 0f);
            data = new DeformationFrameData(_currentBones, [], [], [], default, PoseVersion);
            return handle.IsValid;
        }
    }

    private sealed class RayTracingTestDevice : IRHIDevice, IRHIRayTracingRefitCapability
    {
        private uint _nextBuffer = 1;
        private uint _nextAccelerationStructure = 1;

        public string BackendName => "RayTracingTest";
        public RHIDeviceCapabilities Capabilities { get; } = new("RayTracingTest", 0, true, 6, 6, 3, 0, 1, true, false);
        public ulong CurrentFrameIndex => 0;
        public int FrameLatency => 3;
        public bool HasSwapChain => false;
        public RHIFormat BackBufferFormat => RHIFormat.R8G8B8A8_UNorm;
        public double LastGpuFrameTimeMs => 0;
        public double LastFrameFenceWaitMs => 0;
        public ulong LastFrameUploadBytes => 0;
        public int PendingDeferredReleases => 0;
        public List<(RHIBufferHandle VertexBuffer, uint VertexCount)> BlasBuilds { get; } = [];
        public List<uint> BlasIndexCounts { get; } = [];
        public List<(RHIBufferHandle VertexBuffer, uint VertexCount)> RefitCalls { get; } = [];
        public List<RHIAccelerationStructureHandle> BlasHandles { get; } = [];
        public List<RHIAccelerationStructureHandle> DestroyedAccelerationStructures { get; } = [];
        public List<RHIBufferHandle> DestroyedBuffers { get; } = [];
        public Dictionary<RHIBufferHandle, AibouVertex[]> VertexUploads { get; } = [];
        public RHIRayTracingInstance[] LastTlasInstances { get; private set; } = [];

        public ReadOnlySpan<GpuPassTiming> GetLastGpuPassTimings() => [];
        public RHIBufferHandle CreateBuffer(in RHIBufferDesc desc) => new(_nextBuffer++);
        public void DestroyBuffer(RHIBufferHandle handle) => DestroyedBuffers.Add(handle);
        public void UploadBufferData<T>(RHIBufferHandle handle, ReadOnlySpan<T> data, ulong dstOffsetBytes = 0) where T : unmanaged
        {
            if (typeof(T) == typeof(AibouVertex))
            {
                VertexUploads[handle] = (AibouVertex[])(object)data.ToArray();
            }
        }
        public RHITextureHandle CreateTexture(in RHITextureDesc desc) => new(1);
        public void DestroyTexture(RHITextureHandle handle) { }
        public void UploadTexture2D(RHITextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height) { }
        public void UploadTextureRegion2D(RHITextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint x, uint y, uint width, uint height, uint sourceRowStrideBytes = 0) { }
        public void UploadTextureMip(RHITextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel) { }
        public RHIPipelineHandle CreateGraphicsPipeline(RHIGraphicsPipelineDesc desc) => new(1);
        public RHIPipelineHandle CreateComputePipeline(RHIComputePipelineDesc desc) => new(1);
        public void DestroyPipeline(RHIPipelineHandle handle) { }
        public BindlessDescriptorIndex GetBindlessIndex(RHIBufferHandle handle) => new(0);
        public BindlessDescriptorIndex GetBindlessIndex(RHITextureHandle handle) => new(0);
        public BindlessDescriptorIndex GetBindlessUavIndex(RHITextureHandle handle) => new(0);
        public void BeginFrame() { }
        public IRHICommandList AcquireCommandList(RHIQueueType queueType = RHIQueueType.Graphics) => throw new NotSupportedException();
        public void Submit(IRHICommandList commandList) { }
        public void EndFrame() { }
        public void WaitIdle() { }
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

        public RHIAccelerationStructureHandle CreateBottomLevelAS(
            RHIBufferHandle vertexBuffer,
            uint vertexCount,
            uint vertexStride,
            RHIBufferHandle indexBuffer,
            uint indexCount)
        {
            BlasBuilds.Add((vertexBuffer, vertexCount));
            BlasIndexCounts.Add(indexCount);
            var handle = new RHIAccelerationStructureHandle(_nextAccelerationStructure++);
            BlasHandles.Add(handle);
            return handle;
        }

        public RHIAccelerationStructureHandle CreateTopLevelAS(uint maxInstances)
            => new(_nextAccelerationStructure++);

        public void UpdateTopLevelAS(
            IRHICommandList commandList,
            RHIAccelerationStructureHandle tlas,
            ReadOnlySpan<RHIRayTracingInstance> instances)
        {
            if (LastTlasInstances.Length == 0)
            {
                LastTlasInstances = instances.ToArray();
            }
        }

        public uint GetAccelerationStructureSrvIndex(RHIAccelerationStructureHandle handle) => handle.Value;
        public void DestroyAccelerationStructure(RHIAccelerationStructureHandle handle) =>
            DestroyedAccelerationStructures.Add(handle);

        public void RefitBottomLevelAS(
            IRHICommandList commandList,
            RHIAccelerationStructureHandle blas,
            RHIBufferHandle vertexBuffer,
            uint vertexCount,
            uint vertexStride) =>
            RefitCalls.Add((vertexBuffer, vertexCount));
    }
}
