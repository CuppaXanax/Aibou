using System.Numerics;
using Aibou.Abstractions;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rhi;
using Xunit;

namespace Aibou.UnitTests;

public sealed class BonePaletteAndRsmTests
{
    [Fact]
    public void BonePaletteAllocator_DeduplicatesWithinFrame_AndResetsOnBeginFrame()
    {
        var device = new UploadCountingRhiDevice();
        using var allocator = new BonePaletteAllocator(device);
        allocator.Initialize();
        device.UploadCallCount = 0;

        var curr = new Matrix4x4[] { Matrix4x4.Identity, Matrix4x4.CreateTranslation(1f, 2f, 3f) };
        var prev = new Matrix4x4[] { Matrix4x4.Identity, Matrix4x4.Identity };
        var data = new DeformationFrameData(curr, prev, default, default, new BoundingSphere(Vector3.Zero, 1f), 1UL);

        allocator.BeginFrame(0);
        ulong offA1 = allocator.GetBonePaletteOffset(new DeformationHandle(5), in data);
        ulong offB1 = allocator.GetBonePaletteOffset(new DeformationHandle(42), in data);
        ulong offA2 = allocator.GetBonePaletteOffset(new DeformationHandle(5), in data);
        ulong offOverflow1 = allocator.GetBonePaletteOffset(new DeformationHandle(2048), in data);
        ulong offOverflow2 = allocator.GetBonePaletteOffset(new DeformationHandle(2048), in data);

        Assert.Equal(0UL, offA1);
        Assert.Equal(BonePaletteAllocator.BonePaletteStrideBytes, offB1);
        Assert.Equal(offA1, offA2);
        Assert.Equal(2UL * BonePaletteAllocator.BonePaletteStrideBytes, offOverflow1);
        Assert.Equal(offOverflow1, offOverflow2);
        Assert.Equal(3, allocator.UniqueSkinnedPalettesLastFrame);
        // 3 unique palettes * 2 uploads (curr + prev) = 6 uploads.
        Assert.Equal(6, device.UploadCallCount);

        // Next frame resets slots without needing Array.Clear.
        allocator.BeginFrame(1);
        Assert.Equal(0, allocator.UniqueSkinnedPalettesLastFrame);
        ulong offBNext = allocator.GetBonePaletteOffset(new DeformationHandle(42), in data);
        ulong offANext = allocator.GetBonePaletteOffset(new DeformationHandle(5), in data);
        Assert.Equal(0UL, offBNext);
        Assert.Equal(BonePaletteAllocator.BonePaletteStrideBytes, offANext);
        Assert.Equal(2, allocator.UniqueSkinnedPalettesLastFrame);
        Assert.Equal(10, device.UploadCallCount);
    }

    [Fact]
    public void BonePaletteAllocator_ReturnsMaxValue_WhenPaletteCapacityExceeded()
    {
        var device = new UploadCountingRhiDevice();
        using var allocator = new BonePaletteAllocator(device);
        allocator.Initialize();

        var bones = new Matrix4x4[] { Matrix4x4.Identity };
        var data = new DeformationFrameData(bones, bones, default, default, new BoundingSphere(Vector3.Zero, 1f), 1UL);

        allocator.BeginFrame(0);
        for (uint i = 1; i <= (uint)allocator.MaxSkinnedPalettesPerFrame; i++)
        {
            ulong off = allocator.GetBonePaletteOffset(new DeformationHandle(i), in data);
            Assert.Equal((ulong)(i - 1) * BonePaletteAllocator.BonePaletteStrideBytes, off);
        }

        ulong overflow = allocator.GetBonePaletteOffset(new DeformationHandle((uint)allocator.MaxSkinnedPalettesPerFrame + 10u), in data);
        Assert.Equal(ulong.MaxValue, overflow);
        Assert.Equal(allocator.MaxSkinnedPalettesPerFrame, allocator.UniqueSkinnedPalettesLastFrame);
    }

    [Fact]
    public void SelectRsmLodRange_UsesCoarsestLod_AndFallsBackWhenNoLods()
    {
        var multiLodMesh = new AibouMesh
        {
            Name = "MultiLod",
            Vertices = new AibouVertex[3],
            Indices = new uint[180],
            Lods =
            [
                new MeshLod { IndexOffset = 0, IndexCount = 100 },
                new MeshLod { IndexOffset = 100, IndexCount = 50 },
                new MeshLod { IndexOffset = 150, IndexCount = 30 }
            ]
        };

        var (multiStart, multiCount) = SceneDrawDispatcher.SelectRsmLodRange(multiLodMesh);
        Assert.Equal(150u, multiStart);
        Assert.Equal(30u, multiCount);

        var singleLodMesh = new AibouMesh
        {
            Name = "SingleLod",
            Vertices = new AibouVertex[3],
            Indices = new uint[60],
            Lods = [new MeshLod { IndexOffset = 0, IndexCount = 60 }]
        };

        var (singleStart, singleCount) = SceneDrawDispatcher.SelectRsmLodRange(singleLodMesh);
        Assert.Equal(0u, singleStart);
        Assert.Equal(60u, singleCount);

        var noLodMesh = new AibouMesh
        {
            Name = "NoLod",
            Vertices = new AibouVertex[3],
            Indices = new uint[42],
            Lods = []
        };

        var (fallbackStart, fallbackCount) = SceneDrawDispatcher.SelectRsmLodRange(noLodMesh);
        Assert.Equal(0u, fallbackStart);
        Assert.Equal(42u, fallbackCount);
    }

    [Fact]
    public void RsmFrustumCulling_AcceptsInsideInstance_AndRejectsOutsideInstance()
    {
        Matrix4x4 rsmView = Matrix4x4.CreateLookAt(new Vector3(0f, 20f, 0f), Vector3.Zero, Vector3.UnitZ);
        Matrix4x4 rsmProj = Matrix4x4.CreateOrthographic(20f, 20f, 0.1f, 50f);
        Matrix4x4 rsmVp = rsmView * rsmProj;
        FrustumPlanes rsmFrustum = FrustumPlanes.FromViewProjection(in rsmVp);

        var mesh = new AibouMesh
        {
            Name = "Box",
            Vertices = new AibouVertex[3],
            Indices = new uint[3],
            Bounds = new BoundingBox(new Vector3(-1f, -1f, -1f), new Vector3(1f, 1f, 1f))
        };

        var inside = new RenderInstance
        {
            Active = true,
            WorldMatrix = Matrix4x4.CreateTranslation(2f, 0f, -3f)
        };
        var outside = new RenderInstance
        {
            Active = true,
            WorldMatrix = Matrix4x4.CreateTranslation(100f, 0f, 100f)
        };

        Assert.True(SceneDrawDispatcher.IntersectsMesh(in rsmFrustum, mesh, in inside, null));
        Assert.False(SceneDrawDispatcher.IntersectsMesh(in rsmFrustum, mesh, in outside, null));
    }

    private sealed class UploadCountingRhiDevice : IRhiDevice
    {
        private uint _nextBuffer = 1;
        public int UploadCallCount { get; set; }
        public string BackendName => "Fake";
        public RhiDeviceCapabilities Capabilities { get; } = new("Fake", 0, true, 6, 6, 3, 0, 0, true, false);
        public ulong CurrentFrameIndex => 0;
        public int FrameLatency => 3;
        public bool HasSwapChain => false;
        public RhiFormat BackBufferFormat => RhiFormat.R8G8B8A8_UNorm;
        public double LastGpuFrameTimeMs => 0.0;
        public double LastFrameFenceWaitMs => 0.0;
        public ulong LastFrameUploadBytes => 0;
        public int PendingDeferredReleases => 0;
        public ReadOnlySpan<GpuPassTiming> GetLastGpuPassTimings() => ReadOnlySpan<GpuPassTiming>.Empty;

        public RhiBufferHandle CreateBuffer(in RhiBufferDesc desc) => new(_nextBuffer++);
        public void DestroyBuffer(RhiBufferHandle handle) { }
        public void UploadBufferData<T>(RhiBufferHandle handle, ReadOnlySpan<T> data, ulong dstOffsetBytes = 0) where T : unmanaged =>
            UploadCallCount++;
        public RhiTextureHandle CreateTexture(in RhiTextureDesc desc) => new(1);
        public void DestroyTexture(RhiTextureHandle handle) { }
        public void UploadTexture2D(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height) { }
        public void UploadTextureRegion2D(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint x, uint y, uint width, uint height, uint sourceRowStrideBytes = 0) { }
        public void UploadTextureMip(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel) { }
        public RhiPipelineHandle CreateGraphicsPipeline(RhiGraphicsPipelineDesc desc) => new(1);
        public RhiPipelineHandle CreateComputePipeline(RhiComputePipelineDesc desc) => new(1);
        public void DestroyPipeline(RhiPipelineHandle handle) { }
        public BindlessDescriptorIndex GetBindlessIndex(RhiBufferHandle handle) => new(0);
        public BindlessDescriptorIndex GetBindlessIndex(RhiTextureHandle handle) => new(0);
        public BindlessDescriptorIndex GetBindlessUavIndex(RhiTextureHandle handle) => new(0);
        public void BeginFrame() { }
        public IRhiCommandList AcquireCommandList(RhiQueueType queueType = RhiQueueType.Graphics) => throw new NotSupportedException();
        public void Submit(IRhiCommandList commandList) { }
        public void EndFrame() { }
        public void WaitIdle() { }
        public void ConfigureSwapChain(nint windowHandle, uint width, uint height) { }
        public void ResizeSwapChain(uint width, uint height) { }
        public RhiTextureHandle GetBackBufferTexture() => new(1);
        public void Present(bool vsync = true) { }
        public bool TryReadbackTexture2D(RhiTextureHandle texture, Span<byte> destinationRgba, out uint width, out uint height)
        {
            width = 0;
            height = 0;
            return false;
        }
        public void Dispose() { }
    }
}
