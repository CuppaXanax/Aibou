using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Vulkan;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Aibou.VFX;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class ParticleEventsTests
{
    [Fact]
    public void CounterStructLayoutMatchesDebugAbi()
    {
        Assert.Equal(16, Unsafe.SizeOf<GpuParticleEventCounters>());
        Assert.Equal(0, (int)Marshal.OffsetOf<GpuParticleEventCounters>(nameof(GpuParticleEventCounters.EventCount)));
        Assert.Equal(4, (int)Marshal.OffsetOf<GpuParticleEventCounters>(nameof(GpuParticleEventCounters.DroppedEvents)));
        Assert.Equal(8, (int)Marshal.OffsetOf<GpuParticleEventCounters>(nameof(GpuParticleEventCounters.SpawnedCount)));
        Assert.Equal(12, (int)Marshal.OffsetOf<GpuParticleEventCounters>(nameof(GpuParticleEventCounters.DroppedSpawns)));
    }

    [Fact]
    public void StandaloneEventShadersCompileToDxilAndSpirvOffline()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            return;
        }

        (GeneratedShaderModule Module, ShaderProgramReference Pass)[] stages =
        [
            (VFXShaders.EventReset, VFXShaders.EventResetPass),
            (VFXShaders.EventCapture, VFXShaders.EventCapturePass),
            (VFXShaders.EventGenerate, VFXShaders.EventGeneratePass),
            (VFXShaders.EventCollectFree, VFXShaders.EventCollectFreePass),
            (VFXShaders.EventPrepareDispatch, VFXShaders.EventPrepareDispatchPass),
            (VFXShaders.EventSpawn, VFXShaders.EventSpawnPass)
        ];

        var dxilCompiler = new DxcShaderCompiler();
        var spirvCompiler = new SpirvDxcShaderCompiler();

        foreach (var (module, pass) in stages)
        {
            var resolved = ShaderProgramContractResolver.ResolveProgram(module, pass);
            Assert.Equal(ShaderProgramKind.Compute, resolved.Descriptor.Kind);
            var entry = Assert.Single(resolved.Entries);
            var entryRef = new ShaderEntryReference(pass.ContractAssetId, Guid.Parse(entry.AssetId), entry.Stage);

            ShaderCompileRequest hlslRequest = module.CreateShaderCompileRequest(RHIShaderTarget.Hlsl6_6, entryRef);
            ShaderCompileRequest wgslRequest = module.CreateShaderCompileRequest(RHIShaderTarget.Wgsl, entryRef);
            Assert.False(string.IsNullOrWhiteSpace(hlslRequest.Source));
            Assert.False(string.IsNullOrWhiteSpace(wgslRequest.Source));

            ShaderCompileResult dxil = dxilCompiler.Compile(hlslRequest);
            Assert.NotEmpty(dxil.Bytecode);

            ShaderCompileResult spirv = spirvCompiler.Compile(hlslRequest);
            Assert.NotEmpty(spirv.Bytecode);
        }
    }

    [Fact]
    public void BuilderValidatesBudgetsSourcesAndRouteParameters()
    {
        using var device = new RecordingRHIDevice();
        using var parent = new GpuParticlePool(device, new VFXParticle[16]);
        using var child = new GpuParticlePool(device, new VFXParticle[32]);
        var pipelines = CreateValidPipelines();

        Assert.Throws<InvalidOperationException>(() => new GpuParticleEventRouterBuilder().Floor(0f));
        Assert.Throws<InvalidOperationException>(() => new GpuParticleEventRouterBuilder().On(VFXParticleEventKind.Death, child));
        Assert.Throws<InvalidOperationException>(() => parent.CreateEventRouter().Build(device, pipelines));
        Assert.Throws<ArgumentOutOfRangeException>(() => parent.CreateEventRouter().Budget(0u, 10u));
        Assert.Throws<ArgumentOutOfRangeException>(() => parent.CreateEventRouter().Budget(65535u * 64u + 1u, 10u));
        Assert.Throws<InvalidOperationException>(() => parent.CreateEventRouter()
            .On(VFXParticleEventKind.Death, child, route => route.Count(uint.MaxValue))
            .Build(device, pipelines));
        Assert.Throws<ArgumentOutOfRangeException>(() => parent.CreateEventRouter().Budget(10u, 0u));
        Assert.Throws<ArgumentOutOfRangeException>(() => parent.CreateEventRouter().Floor(float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => parent.CreateEventRouter().Floor(0f, -1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => parent.CreateEventRouter().On(VFXParticleEventKind.Death, child, count: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => parent.CreateEventRouter()
            .On(VFXParticleEventKind.Spawn, child, r => r.Lifetime(0f, 1f)));
        Assert.Throws<ArgumentOutOfRangeException>(() => parent.CreateEventRouter()
            .On(VFXParticleEventKind.Spawn, child, r => r.Lifetime(2f, 1f)));
        Assert.Throws<ArgumentOutOfRangeException>(() => parent.CreateEventRouter()
            .On(VFXParticleEventKind.Spawn, child, r => r.Speed(-1f, 1f)));
        Assert.Throws<ArgumentOutOfRangeException>(() => parent.CreateEventRouter()
            .On(VFXParticleEventKind.Spawn, child, r => r.Size(3f, 2f)));
        Assert.Throws<InvalidOperationException>(() => parent.CreateEventRouter()
            .On(VFXParticleEventKind.Death, child)
            .Build(device, default));
    }

    [Fact]
    public void RouterRecordsIndirectGpuDispatchDebugCountersAbiAndZeroAllocations()
    {
        using var device = new RecordingRHIDevice();
        using var parent = new GpuParticlePool(device, new VFXParticle[64]);
        using var sparks = new GpuParticlePool(device, new VFXParticle[32]);
        using var embers = new GpuParticlePool(device, new VFXParticle[48]);

        int resolveCount = 0;
        var pipelines = GpuParticleEventPipelines.Bind((_, _) => new RHIPipelineHandle((uint)++resolveCount));
        Assert.Equal(6, resolveCount);

        using var router = parent.CreateEventRouter()
            .Budget(maxEvents: 128u, maxSpawns: 256u)
            .Floor(0f)
            .On(VFXParticleEventKind.Spawn, sparks, r => r.Count(1).Lifetime(0.5f, 1f).Color(Vector4.One))
            .On(VFXParticleEventKind.Collision, sparks, r => r.Count(3).InheritVelocity(0.5f))
            .On(VFXParticleEventKind.Death, embers, count: 2, inheritVelocity: 0.25f)
            .Build(device, pipelines);

        Assert.Equal(128u, router.MaxEvents);
        Assert.Equal(256u, router.MaxSpawns);
        Assert.Equal(3, router.RouteCount);

        // Verify debug ABI buffer creation: StructuredBuffer<uint> with SRV + UAV + CopySrc + CopyDst, stride 4, >= 4 words.
        RHIBufferDesc counterDesc = device.Buffers[router.Counters];
        Assert.Equal(sizeof(uint), (int)counterDesc.StructureStrideBytes);
        Assert.True(counterDesc.SizeBytes >= 4UL * sizeof(uint));
        Assert.True(counterDesc.Usage.HasFlag(RHIBufferUsage.ShaderResource));
        Assert.True(counterDesc.Usage.HasFlag(RHIBufferUsage.UnorderedAccess));
        Assert.True(counterDesc.Usage.HasFlag(RHIBufferUsage.CopySrc));

        RHIBufferDesc indirectDesc = device.Buffers[router.IndirectDispatchArgs];
        Assert.True(indirectDesc.Usage.HasFlag(RHIBufferUsage.IndirectArgument));
        Assert.True(indirectDesc.Usage.HasFlag(RHIBufferUsage.UnorderedAccess));

        var cmd = (RecordingCommandList)device.AcquireCommandList();
        var frame = new VFXFrame { DeltaTime = 1f / 60f, Time = 0.5f, Seed = 42u };

        // Warm once to verify states and transitions.
        router.Capture(cmd);
        router.Route(cmd, frame);

        // No CPU readback for routing.
        Assert.Equal(0, device.ReadbackCalls);

        // Indirect dispatch recorded once per distinct target pool (sparks, embers).
        Assert.Equal(2, cmd.IndirectDispatches.Count);
        Assert.All(cmd.IndirectDispatches, d =>
        {
            Assert.Equal(router.IndirectDispatchArgs, d.ArgsBuffer);
            Assert.Equal(0u, d.OffsetBytes);
        });

        // Debug ABI: Counters and target pools must be in ShaderResource after Route.
        Assert.Equal(RHIResourceState.ShaderResource, cmd.LastState[router.Counters]);
        Assert.Equal(RHIResourceState.ShaderResource, cmd.LastState[router.Events]);
        Assert.Equal(RHIResourceState.IndirectArgument, cmd.LastState[router.IndirectDispatchArgs]);
        Assert.Equal(RHIResourceState.ShaderResource, cmd.LastState[sparks.Buffer]);
        Assert.Equal(RHIResourceState.ShaderResource, cmd.LastState[embers.Buffer]);

        // Zero managed allocations during steady-state Capture and Route recording.
        cmd.ResetCounts();
        AllocationGate.AssertZeroAllocation(() =>
        {
            router.Capture(cmd);
            router.Route(cmd, frame);
        });

        // Cleanup destroys all router buffers and pipelines.
        router.Dispose();
        Assert.Equal(3, device.Buffers.Count);
        Assert.Contains(parent.Buffer, device.Buffers.Keys);
        Assert.Contains(sparks.Buffer, device.Buffers.Keys);
        Assert.Contains(embers.Buffer, device.Buffers.Keys);

        pipelines.Destroy(device);
        Assert.Equal(6, device.DestroyedPipelines.Count);
    }

    private static GpuParticleEventPipelines CreateValidPipelines() => new(
        new RHIPipelineHandle(1),
        new RHIPipelineHandle(2),
        new RHIPipelineHandle(3),
        new RHIPipelineHandle(4),
        new RHIPipelineHandle(5),
        new RHIPipelineHandle(6));

    private sealed class RecordingRHIDevice : IRHIDevice
    {
        private uint _nextBufferId = 1u;
        private readonly RecordingCommandList _cmd = new();

        public Dictionary<RHIBufferHandle, RHIBufferDesc> Buffers { get; } = [];
        public List<RHIPipelineHandle> DestroyedPipelines { get; } = [];
        public int ReadbackCalls { get; private set; }

        public string BackendName => "Recording";
        public RHIDeviceCapabilities Capabilities => new("Recording", 0, false, 6, 6, 0, 0, 0, false, false)
        {
            ShaderTarget = RHIShaderTarget.Hlsl6_6
        };
        public ulong CurrentFrameIndex => 0;
        public int FrameLatency => 1;
        public bool HasSwapChain => false;
        public RHIFormat BackBufferFormat => RHIFormat.R8G8B8A8_UNorm;
        public double LastGpuFrameTimeMs => 0;
        public double LastFrameFenceWaitMs => 0;
        public ulong LastFrameUploadBytes => 0;
        public int PendingDeferredReleases => 0;

        public RHIBufferHandle CreateBuffer(in RHIBufferDesc desc)
        {
            var handle = new RHIBufferHandle(_nextBufferId++);
            Buffers[handle] = desc;
            return handle;
        }

        public void DestroyBuffer(RHIBufferHandle handle) => Buffers.Remove(handle);
        public void UploadBufferData<T>(RHIBufferHandle handle, ReadOnlySpan<T> data, ulong dstOffsetBytes = 0) where T : unmanaged { }
        public bool TryCopyReadbackBuffer(RHIBufferHandle handle, Span<byte> destination, ulong sourceOffsetBytes = 0)
        {
            ReadbackCalls++;
            return false;
        }

        public RHITextureHandle CreateTexture(in RHITextureDesc desc) => default;
        public void DestroyTexture(RHITextureHandle handle) { }
        public void UploadTexture2D(RHITextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height) { }
        public void UploadTextureRegion2D(RHITextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint x, uint y, uint width, uint height, uint sourceRowStrideBytes = 0) { }
        public void UploadTextureMip(RHITextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel) { }
        public RHIPipelineHandle CreateGraphicsPipeline(RHIGraphicsPipelineDesc desc) => default;
        public RHIPipelineHandle CreateComputePipeline(RHIComputePipelineDesc desc) => default;
        public void DestroyPipeline(RHIPipelineHandle handle) => DestroyedPipelines.Add(handle);
        public BindlessDescriptorIndex GetBindlessIndex(RHIBufferHandle handle) => default;
        public BindlessDescriptorIndex GetBindlessIndex(RHITextureHandle handle) => default;
        public BindlessDescriptorIndex GetBindlessUavIndex(RHITextureHandle handle) => default;
        public void BeginFrame() { }
        public IRHICommandList AcquireCommandList(RHIQueueType queueType = RHIQueueType.Graphics) => _cmd;
        public void Submit(IRHICommandList commandList) { }
        public void EndFrame() { }
        public void WaitIdle() { }
        public void ConfigureSwapChain(nint windowHandle, uint width, uint height) { }
        public void ResizeSwapChain(uint width, uint height) { }
        public RHITextureHandle GetBackBufferTexture() => default;
        public void Present(bool vsync = true) { }
        public bool TryReadbackTexture2D(RHITextureHandle texture, Span<byte> destinationRgba, out uint width, out uint height)
        {
            width = 0;
            height = 0;
            return false;
        }
        public ReadOnlySpan<GpuPassTiming> GetLastGpuPassTimings() => [];
        public void Dispose() { }
    }

    private sealed class RecordingCommandList : IRHICommandList
    {
        public Dictionary<RHIBufferHandle, RHIResourceState> LastState { get; } = [];
        public List<(RHIBufferHandle ArgsBuffer, uint OffsetBytes)> IndirectDispatches { get; } = [];
        public int DirectDispatchCount { get; private set; }
        public bool TrackAllocations { get; set; } = true;

        public RHIQueueType QueueType => RHIQueueType.Graphics;

        public void ResetCounts()
        {
            TrackAllocations = false;
            DirectDispatchCount = 0;
            IndirectDispatches.Clear();
        }

        public void BeginProfileScope(string name) { }
        public void EndProfileScope() { }
        public void ResourceBarrier(ReadOnlySpan<RHIResourceBarrier> barriers)
        {
            if (!TrackAllocations) { return; }
            foreach (ref readonly var b in barriers)
            {
                if (b.Buffer.IsValid)
                {
                    LastState[b.Buffer] = b.After;
                }
            }
        }
        public void SetRenderTargets(ReadOnlySpan<RHITextureHandle> colorTargets, RHITextureHandle depthTarget = default) { }
        public void ClearRenderTarget(RHITextureHandle target, Color4 color) { }
        public void ClearDepthStencil(RHITextureHandle target, float depth = 1, byte stencil = 0) { }
        public void SetViewport(in RHIViewport viewport) { }
        public void SetScissor(in RHIScissorRect scissor) { }
        public void SetPipeline(RHIPipelineHandle pipeline) { }
        public void SetStencilReference(uint reference) { }
        public void SetBlendConstant(Color4 factor) { }
        public void SetShaderConstants(uint group, uint binding, ReadOnlySpan<uint> values) { }
        public void SetShaderBuffer(uint group, uint binding, RHIBindingKind kind, RHIBufferHandle buffer, ulong offsetBytes = 0) { }
        public void SetShaderTexture(uint group, uint binding, RHITextureHandle texture, bool writable = false) { }
        public void SetShaderSampler(uint group, uint binding, RHIBindingSamplerType sampler) { }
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
        public void Dispatch(uint groupCountX, uint groupCountY, uint groupCountZ) => DirectDispatchCount++;
        public void DispatchIndirect(RHIBufferHandle argsBuffer, uint argsOffsetBytes = 0)
        {
            if (TrackAllocations)
            {
                IndirectDispatches.Add((argsBuffer, argsOffsetBytes));
            }
        }
        public void CopyBuffer(RHIBufferHandle dst, ulong dstOffset, RHIBufferHandle src, ulong srcOffset, ulong sizeBytes) { }
        public void CopyTexture(RHITextureHandle dst, RHITextureHandle src) { }
        public void CopyTextureRegion(RHITextureHandle dst, uint dstX, uint dstY, RHITextureHandle src, uint srcX, uint srcY, uint width, uint height) { }
    }
}
