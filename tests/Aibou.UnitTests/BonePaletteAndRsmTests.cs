using System.Numerics;
using Aibou.Core.Deformation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Platform.Web;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.RHI;
using Aibou.RHI.WebGpu;
using Xunit;

namespace Aibou.UnitTests;

public sealed class BonePaletteAndRsmTests
{
    [Fact]
    public void BonePaletteAllocator_StagesEntireLargePoseOrRejectsWithoutConsumingSpace()
    {
        using var device = new UploadCountingRHIDevice();
        using var allocator = new BonePaletteAllocator(device, 8);
        var matrices = new Matrix4x4[513];
        var data = new DeformationFrameData(matrices, matrices, default, default, default, 1);
        allocator.BeginFrame(0);
        Assert.Equal(0UL, allocator.GetBonePaletteOffset(new DeformationHandle(1), in data));
        Assert.Equal(516, allocator.BoneMatrixCountLastFrame);
        Assert.Equal(ulong.MaxValue, allocator.GetBonePaletteOffset(new DeformationHandle(5000), in data));
        Assert.Equal(516, allocator.BoneMatrixCountLastFrame);
        Assert.Equal(1, allocator.UniqueSkinnedPalettesLastFrame);
    }

    [Fact]
    public void BonePaletteAllocator_DeduplicatesWithinFrame_AndResetsOnBeginFrame()
    {
        using var device = new UploadCountingRHIDevice();
        using var allocator = new BonePaletteAllocator(device);
        allocator.Initialize();
        device.UploadCallCount = 0;

        var curr = new Matrix4x4[] { Matrix4x4.Identity, Matrix4x4.CreateTranslation(1f, 2f, 3f) };
        var prev = new Matrix4x4[] { Matrix4x4.Identity, Matrix4x4.Identity };
        var data = new DeformationFrameData(curr, prev, default, default, new BoundingSphere(Vector3.Zero, 1f), 1UL);

        allocator.BeginFrame(0);
        ulong offA1 = allocator.GetBonePaletteOffset(new DeformationHandle(5), in data);
        var stream = new DeformationFrameData(curr, prev, default, default, data.LocalBounds, 1UL, new DeformationHandle(5));
        Assert.Equal(offA1, allocator.GetBonePaletteOffset(new DeformationHandle(6), in stream));
        ulong offB1 = allocator.GetBonePaletteOffset(new DeformationHandle(42), in data);
        ulong offA2 = allocator.GetBonePaletteOffset(new DeformationHandle(5), in data);
        ulong offOverflow1 = allocator.GetBonePaletteOffset(new DeformationHandle(2048), in data);
        ulong offOverflow2 = allocator.GetBonePaletteOffset(new DeformationHandle(2048), in data);

        Assert.Equal(0UL, offA1);
        Assert.Equal(4UL * BonePaletteAllocator.BoneMatrixSizeBytes, offB1);
        Assert.Equal(offA1, offA2);
        Assert.Equal(8UL * BonePaletteAllocator.BoneMatrixSizeBytes, offOverflow1);
        Assert.Equal(offOverflow1, offOverflow2);
        Assert.Equal(3, allocator.UniqueSkinnedPalettesLastFrame);
        Assert.Equal(0, device.UploadCallCount);
        allocator.FlushUploads();
        Assert.Equal(2, device.UploadCallCount);

        // Next frame resets slots without needing Array.Clear.
        allocator.BeginFrame(1);
        Assert.Equal(0, allocator.UniqueSkinnedPalettesLastFrame);
        ulong offBNext = allocator.GetBonePaletteOffset(new DeformationHandle(42), in data);
        ulong offANext = allocator.GetBonePaletteOffset(new DeformationHandle(5), in data);
        Assert.Equal(0UL, offBNext);
        Assert.Equal(4UL * BonePaletteAllocator.BoneMatrixSizeBytes, offANext);
        Assert.Equal(2, allocator.UniqueSkinnedPalettesLastFrame);
        allocator.FlushUploads();
        Assert.Equal(4, device.UploadCallCount);
    }

    [Fact]
    public void BonePaletteAllocator_ReturnsMaxValue_WhenPaletteCapacityExceeded()
    {
        using var device = new UploadCountingRHIDevice();
        using var allocator = new BonePaletteAllocator(device);
        allocator.Initialize();

        var bones = new Matrix4x4[] { Matrix4x4.Identity };
        var data = new DeformationFrameData(bones, bones, default, default, new BoundingSphere(Vector3.Zero, 1f), 1UL);

        allocator.BeginFrame(0);
        for (uint i = 1; i <= (uint)allocator.MaxSkinnedPalettesPerFrame; i++)
        {
            ulong off = allocator.GetBonePaletteOffset(new DeformationHandle(i), in data);
            Assert.Equal((ulong)(i - 1) * 4UL * BonePaletteAllocator.BoneMatrixSizeBytes, off);
        }

        ulong overflow = allocator.GetBonePaletteOffset(new DeformationHandle((uint)allocator.MaxSkinnedPalettesPerFrame + 10u), in data);
        Assert.Equal(ulong.MaxValue, overflow);
        Assert.Equal(allocator.MaxSkinnedPalettesPerFrame, allocator.UniqueSkinnedPalettesLastFrame);
    }

    [Fact]
    public void BonePaletteAllocator_PacksVariableLengthPalettesAndBulkUploadsExactlyTwice()
    {
        using var device = new UploadCountingRHIDevice();
        using var allocator = new BonePaletteAllocator(device, maxPalettesPerFrame: 8);
        allocator.Initialize();
        device.UploadCallCount = 0;

        Matrix4x4[] twoBones = [Matrix4x4.Identity, Matrix4x4.CreateTranslation(1f, 0f, 0f)];
        Matrix4x4[] oneBone = [Matrix4x4.Identity];
        var twoBoneData = new DeformationFrameData(
            twoBones, twoBones, default, default, new BoundingSphere(Vector3.Zero, 1f), 1UL);
        var oneBoneData = new DeformationFrameData(
            oneBone, oneBone, default, default, new BoundingSphere(Vector3.Zero, 1f), 1UL);

        allocator.BeginFrame(0);
        Assert.Equal(0UL, allocator.GetBonePaletteOffset(new DeformationHandle(1), in twoBoneData));
        Assert.Equal(256UL, allocator.GetBonePaletteOffset(new DeformationHandle(2), in oneBoneData));
        Assert.Equal(512UL, allocator.GetBonePaletteOffset(new DeformationHandle(3), in twoBoneData));
        Assert.Equal(12, allocator.BoneMatrixCountLastFrame);
        Assert.Equal(0, device.UploadCallCount);

        allocator.FlushUploads();
        Assert.Equal(2, device.UploadCallCount);
        Assert.Equal(8 * BonePaletteAllocator.DefaultMatricesPerPalette, allocator.MaxBonesPerFrame);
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

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000", Justification = "The host-owned WebGPU device disposes its bridge during host shutdown.")]
    public void OutlineAndTransparentPasses_CullFrustumAndConfiguredThresholds()
    {
        var bridge = new NullWebGpuBridge { PreferredCanvasFormat = RHIFormat.R8G8B8A8_UNorm };
        using var host = AibouHostBuilder.Create()
            .UseWebPlatform(o =>
            {
                o.Width = 64;
                o.Height = 64;
            })
            .UseWebGpuRHI(o =>
            {
                o.InitialWidth = 64;
                o.InitialHeight = 64;
                o.Bridge = bridge;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = 64;
                o.Height = 64;
                o.EnableSky = false;
                o.EnableSsao = false;
                o.EnableProbeGi = false;
            })
            .Build();
        host.Start();

        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        renderer.Scene.SunLight.CastsShadows = false;
        var content = host.Services.GetRequiredService<ContentManager>();
        var mesh = content.RegisterMesh(CreateBoundedTriangle());
        var outlineMaterialAsset = new AibouMaterial { Name = "OutlineCull", Scalars = { [MaterialParameterNames.OutlineWidth] = 0.02f } };
        var outlineMaterial = content.RegisterMaterial(outlineMaterialAsset);

        host.RunFrames(1);
        int noGeometryDraws = renderer.DrawCallsLastFrame;
        renderer.Scene.AddInstance(mesh, outlineMaterial, Matrix4x4.Identity);
        host.RunFrames(1);
        int unlimitedOutlineDraws = renderer.DrawCallsLastFrame;
        Assert.True(unlimitedOutlineDraws > 0);

        renderer.Options.OutlineMaxDistance = 1f;
        renderer.Scene.GetInstancesSpan()[0].WorldMatrix = Matrix4x4.CreateTranslation(0f, 0f, -4f);
        host.RunFrames(1);
        Assert.Equal(unlimitedOutlineDraws - 1, renderer.DrawCallsLastFrame);

        renderer.Scene.GetInstancesSpan()[0].WorldMatrix = Matrix4x4.CreateTranslation(100f, 0f, 0f);
        host.RunFrames(1);
        Assert.Equal(noGeometryDraws, renderer.DrawCallsLastFrame);

        renderer.Options.OutlineMaxDistance = 0f;
        var transparentMaterial = content.RegisterMaterial(new AibouMaterial
        {
            Name = "TransparentCull",
            BlendMode = MaterialBlendMode.AlphaBlend
        });
        renderer.Scene.AddInstance(mesh, transparentMaterial, Matrix4x4.Identity);
        host.RunFrames(1);
        Assert.True(renderer.DrawCallsLastFrame > 0);

        renderer.Options.TransparentMinScreenRadiusPx = 1000f;
        host.RunFrames(1);
        Assert.Equal(noGeometryDraws, renderer.DrawCallsLastFrame);

        renderer.Options.TransparentMinScreenRadiusPx = 0f;
        renderer.Scene.GetInstancesSpan()[1].WorldMatrix = Matrix4x4.CreateTranslation(100f, 0f, 0f);
        host.RunFrames(1);
        Assert.Equal(noGeometryDraws, renderer.DrawCallsLastFrame);
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000", Justification = "The host-owned WebGPU device disposes its bridge during host shutdown.")]
    public void ExecuteRsmDraws_InstancingKeepsDrawCountFlatForCompatibleInstances()
    {
        var bridge = new NullWebGpuBridge { PreferredCanvasFormat = RHIFormat.R8G8B8A8_UNorm };
        using var host = AibouHostBuilder.Create()
            .UseWebPlatform(o =>
            {
                o.Width = 64;
                o.Height = 64;
            })
            .UseWebGpuRHI(o =>
            {
                o.InitialWidth = 64;
                o.InitialHeight = 64;
                o.Bridge = bridge;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = 64;
                o.Height = 64;
                o.EnableSky = false;
                o.EnableSsao = false;
                o.EnableProbeGi = true;
                o.RsmUpdateInterval = 1;
            })
            .Build();
        host.Start();

        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        var mesh = content.RegisterMesh(CreateBoundedTriangle());
        var material = content.RegisterMaterial(new AibouMaterial { Name = "RsmBatch" });
        host.RunFrames(2);

        renderer.Scene.AddInstance(mesh, material, Matrix4x4.CreateTranslation(-0.2f, 0f, 0f));
        host.RunFrames(1);
        int singleCharacterDraws = renderer.DrawCallsLastFrame;
        renderer.Scene.AddInstance(mesh, material, Matrix4x4.CreateTranslation(0.2f, 0f, 0f));
        renderer.Scene.AddInstance(mesh, material, Matrix4x4.CreateTranslation(0f, 0f, -0.2f));
        host.RunFrames(1);

        Assert.Equal(singleCharacterDraws, renderer.DrawCallsLastFrame);
    }

    private static AibouMesh CreateBoundedTriangle() => new()
    {
        Vertices =
        [
            new AibouVertex { Position = new(-0.5f, -0.5f, 0f), Normal = Vector3.UnitZ },
            new AibouVertex { Position = new(0.5f, -0.5f, 0f), Normal = Vector3.UnitZ },
            new AibouVertex { Position = new(0f, 0.5f, 0f), Normal = Vector3.UnitZ }
        ],
        Indices = [0, 1, 2],
        Bounds = new BoundingBox(new Vector3(-0.5f), new Vector3(0.5f))
    };

    private sealed class UploadCountingRHIDevice : IRHIDevice
    {
        private uint _nextBuffer = 1;
        public int UploadCallCount { get; set; }
        public string BackendName => "Fake";
        public RHIDeviceCapabilities Capabilities { get; } = new("Fake", 0, true, 6, 6, 3, 0, 0, true, false);
        public ulong CurrentFrameIndex => 0;
        public int FrameLatency => 3;
        public bool HasSwapChain => false;
        public RHIFormat BackBufferFormat => RHIFormat.R8G8B8A8_UNorm;
        public double LastGpuFrameTimeMs => 0.0;
        public double LastFrameFenceWaitMs => 0.0;
        public ulong LastFrameUploadBytes => 0;
        public int PendingDeferredReleases => 0;
        public ReadOnlySpan<GpuPassTiming> GetLastGpuPassTimings() => ReadOnlySpan<GpuPassTiming>.Empty;

        public RHIBufferHandle CreateBuffer(in RHIBufferDesc desc) => new(_nextBuffer++);
        public void DestroyBuffer(RHIBufferHandle handle) { }
        public void UploadBufferData<T>(RHIBufferHandle handle, ReadOnlySpan<T> data, ulong dstOffsetBytes = 0) where T : unmanaged =>
            UploadCallCount++;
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
    }
}
