using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Rhi.Vulkan;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Aibou.Vfx;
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
            (VfxShaders.EventReset, VfxShaders.EventResetPass),
            (VfxShaders.EventCapture, VfxShaders.EventCapturePass),
            (VfxShaders.EventGenerate, VfxShaders.EventGeneratePass),
            (VfxShaders.EventCollectFree, VfxShaders.EventCollectFreePass),
            (VfxShaders.EventPrepareDispatch, VfxShaders.EventPrepareDispatchPass),
            (VfxShaders.EventSpawn, VfxShaders.EventSpawnPass)
        ];

        var dxilCompiler = new DxcShaderCompiler();
        var spirvCompiler = new SpirvDxcShaderCompiler();

        foreach (var (module, pass) in stages)
        {
            var resolved = ShaderProgramContractResolver.ResolveProgram(module, pass);
            Assert.Equal(ShaderProgramKind.Compute, resolved.Descriptor.Kind);
            var entry = Assert.Single(resolved.Entries);
            var entryRef = new ShaderEntryReference(pass.ContractAssetId, Guid.Parse(entry.AssetId), entry.Stage);

            ShaderCompileRequest hlslRequest = module.CreateShaderCompileRequest(RhiShaderTarget.Hlsl6_6, entryRef);
            ShaderCompileRequest wgslRequest = module.CreateShaderCompileRequest(RhiShaderTarget.Wgsl, entryRef);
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
        using var device = new RecordingRhiDevice();
        using var parent = new GpuParticlePool(device, new VfxParticle[16]);
        using var child = new GpuParticlePool(device, new VfxParticle[32]);
        var pipelines = CreateValidPipelines();

        Assert.Throws<InvalidOperationException>(() => new GpuParticleEventRouterBuilder().Floor(0f));
        Assert.Throws<InvalidOperationException>(() => new GpuParticleEventRouterBuilder().On(VfxParticleEventKind.Death, child));
        Assert.Throws<InvalidOperationException>(() => parent.CreateEventRouter().Build(device, pipelines));
        Assert.Throws<ArgumentOutOfRangeException>(() => parent.CreateEventRouter().Budget(0u, 10u));
        Assert.Throws<ArgumentOutOfRangeException>(() => parent.CreateEventRouter().Budget(65535u * 64u + 1u, 10u));
        Assert.Throws<InvalidOperationException>(() => parent.CreateEventRouter()
            .On(VfxParticleEventKind.Death, child, route => route.Count(uint.MaxValue))
            .Build(device, pipelines));
        Assert.Throws<ArgumentOutOfRangeException>(() => parent.CreateEventRouter().Budget(10u, 0u));
        Assert.Throws<ArgumentOutOfRangeException>(() => parent.CreateEventRouter().Floor(float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => parent.CreateEventRouter().Floor(0f, -1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => parent.CreateEventRouter().On(VfxParticleEventKind.Death, child, count: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => parent.CreateEventRouter()
            .On(VfxParticleEventKind.Spawn, child, r => r.Lifetime(0f, 1f)));
        Assert.Throws<ArgumentOutOfRangeException>(() => parent.CreateEventRouter()
            .On(VfxParticleEventKind.Spawn, child, r => r.Lifetime(2f, 1f)));
        Assert.Throws<ArgumentOutOfRangeException>(() => parent.CreateEventRouter()
            .On(VfxParticleEventKind.Spawn, child, r => r.Speed(-1f, 1f)));
        Assert.Throws<ArgumentOutOfRangeException>(() => parent.CreateEventRouter()
            .On(VfxParticleEventKind.Spawn, child, r => r.Size(3f, 2f)));
        Assert.Throws<InvalidOperationException>(() => parent.CreateEventRouter()
            .On(VfxParticleEventKind.Death, child)
            .Build(device, default));
    }

    [Fact]
    public void RouterRecordsIndirectGpuDispatchDebugCountersAbiAndZeroAllocations()
    {
        using var device = new RecordingRhiDevice();
        using var parent = new GpuParticlePool(device, new VfxParticle[64]);
        using var sparks = new GpuParticlePool(device, new VfxParticle[32]);
        using var embers = new GpuParticlePool(device, new VfxParticle[48]);

        int resolveCount = 0;
        var pipelines = GpuParticleEventPipelines.Bind((_, _) => new RhiPipelineHandle((uint)++resolveCount));
        Assert.Equal(6, resolveCount);

        using var router = parent.CreateEventRouter()
            .Budget(maxEvents: 128u, maxSpawns: 256u)
            .Floor(0f)
            .On(VfxParticleEventKind.Spawn, sparks, r => r.Count(1).Lifetime(0.5f, 1f).Color(Vector4.One))
            .On(VfxParticleEventKind.Collision, sparks, r => r.Count(3).InheritVelocity(0.5f))
            .On(VfxParticleEventKind.Death, embers, count: 2, inheritVelocity: 0.25f)
            .Build(device, pipelines);

        Assert.Equal(128u, router.MaxEvents);
        Assert.Equal(256u, router.MaxSpawns);
        Assert.Equal(3, router.RouteCount);

        // Verify debug ABI buffer creation: StructuredBuffer<uint> with SRV + UAV + CopySrc + CopyDst, stride 4, >= 4 words.
        RhiBufferDesc counterDesc = device.Buffers[router.Counters];
        Assert.Equal(sizeof(uint), (int)counterDesc.StructureStrideBytes);
        Assert.True(counterDesc.SizeBytes >= 4UL * sizeof(uint));
        Assert.True(counterDesc.Usage.HasFlag(RhiBufferUsage.ShaderResource));
        Assert.True(counterDesc.Usage.HasFlag(RhiBufferUsage.UnorderedAccess));
        Assert.True(counterDesc.Usage.HasFlag(RhiBufferUsage.CopySrc));

        RhiBufferDesc indirectDesc = device.Buffers[router.IndirectDispatchArgs];
        Assert.True(indirectDesc.Usage.HasFlag(RhiBufferUsage.IndirectArgument));
        Assert.True(indirectDesc.Usage.HasFlag(RhiBufferUsage.UnorderedAccess));

        var cmd = (RecordingCommandList)device.AcquireCommandList();
        var frame = new VfxFrame { DeltaTime = 1f / 60f, Time = 0.5f, Seed = 42u };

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
        Assert.Equal(RhiResourceState.ShaderResource, cmd.LastState[router.Counters]);
        Assert.Equal(RhiResourceState.ShaderResource, cmd.LastState[router.Events]);
        Assert.Equal(RhiResourceState.IndirectArgument, cmd.LastState[router.IndirectDispatchArgs]);
        Assert.Equal(RhiResourceState.ShaderResource, cmd.LastState[sparks.Buffer]);
        Assert.Equal(RhiResourceState.ShaderResource, cmd.LastState[embers.Buffer]);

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
        new RhiPipelineHandle(1),
        new RhiPipelineHandle(2),
        new RhiPipelineHandle(3),
        new RhiPipelineHandle(4),
        new RhiPipelineHandle(5),
        new RhiPipelineHandle(6));

    private sealed class RecordingRhiDevice : IRhiDevice
    {
        private uint _nextBufferId = 1u;
        private readonly RecordingCommandList _cmd = new();

        public Dictionary<RhiBufferHandle, RhiBufferDesc> Buffers { get; } = [];
        public List<RhiPipelineHandle> DestroyedPipelines { get; } = [];
        public int ReadbackCalls { get; private set; }

        public string BackendName => "Recording";
        public RhiDeviceCapabilities Capabilities => new("Recording", 0, false, 6, 6, 0, 0, 0, false, false)
        {
            ShaderTarget = RhiShaderTarget.Hlsl6_6
        };
        public ulong CurrentFrameIndex => 0;
        public int FrameLatency => 1;
        public bool HasSwapChain => false;
        public RhiFormat BackBufferFormat => RhiFormat.R8G8B8A8_UNorm;
        public double LastGpuFrameTimeMs => 0;
        public double LastFrameFenceWaitMs => 0;
        public ulong LastFrameUploadBytes => 0;
        public int PendingDeferredReleases => 0;

        public RhiBufferHandle CreateBuffer(in RhiBufferDesc desc)
        {
            var handle = new RhiBufferHandle(_nextBufferId++);
            Buffers[handle] = desc;
            return handle;
        }

        public void DestroyBuffer(RhiBufferHandle handle) => Buffers.Remove(handle);
        public void UploadBufferData<T>(RhiBufferHandle handle, ReadOnlySpan<T> data, ulong dstOffsetBytes = 0) where T : unmanaged { }
        public bool TryCopyReadbackBuffer(RhiBufferHandle handle, Span<byte> destination, ulong sourceOffsetBytes = 0)
        {
            ReadbackCalls++;
            return false;
        }

        public RhiTextureHandle CreateTexture(in RhiTextureDesc desc) => default;
        public void DestroyTexture(RhiTextureHandle handle) { }
        public void UploadTexture2D(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height) { }
        public void UploadTextureRegion2D(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint x, uint y, uint width, uint height, uint sourceRowStrideBytes = 0) { }
        public void UploadTextureMip(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel) { }
        public RhiPipelineHandle CreateGraphicsPipeline(RhiGraphicsPipelineDesc desc) => default;
        public RhiPipelineHandle CreateComputePipeline(RhiComputePipelineDesc desc) => default;
        public void DestroyPipeline(RhiPipelineHandle handle) => DestroyedPipelines.Add(handle);
        public BindlessDescriptorIndex GetBindlessIndex(RhiBufferHandle handle) => default;
        public BindlessDescriptorIndex GetBindlessIndex(RhiTextureHandle handle) => default;
        public BindlessDescriptorIndex GetBindlessUavIndex(RhiTextureHandle handle) => default;
        public void BeginFrame() { }
        public IRhiCommandList AcquireCommandList(RhiQueueType queueType = RhiQueueType.Graphics) => _cmd;
        public void Submit(IRhiCommandList commandList) { }
        public void EndFrame() { }
        public void WaitIdle() { }
        public void ConfigureSwapChain(nint windowHandle, uint width, uint height) { }
        public void ResizeSwapChain(uint width, uint height) { }
        public RhiTextureHandle GetBackBufferTexture() => default;
        public void Present(bool vsync = true) { }
        public bool TryReadbackTexture2D(RhiTextureHandle texture, Span<byte> destinationRgba, out uint width, out uint height)
        {
            width = 0;
            height = 0;
            return false;
        }
        public ReadOnlySpan<GpuPassTiming> GetLastGpuPassTimings() => [];
        public void Dispose() { }
    }

    private sealed class RecordingCommandList : IRhiCommandList
    {
        public Dictionary<RhiBufferHandle, RhiResourceState> LastState { get; } = [];
        public List<(RhiBufferHandle ArgsBuffer, uint OffsetBytes)> IndirectDispatches { get; } = [];
        public int DirectDispatchCount { get; private set; }
        public bool TrackAllocations { get; set; } = true;

        public RhiQueueType QueueType => RhiQueueType.Graphics;

        public void ResetCounts()
        {
            TrackAllocations = false;
            DirectDispatchCount = 0;
            IndirectDispatches.Clear();
        }

        public void BeginProfileScope(string name) { }
        public void EndProfileScope() { }
        public void ResourceBarrier(ReadOnlySpan<RhiResourceBarrier> barriers)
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
        public void SetRenderTargets(ReadOnlySpan<RhiTextureHandle> colorTargets, RhiTextureHandle depthTarget = default) { }
        public void ClearRenderTarget(RhiTextureHandle target, Color4 color) { }
        public void ClearDepthStencil(RhiTextureHandle target, float depth = 1, byte stencil = 0) { }
        public void SetViewport(in RhiViewport viewport) { }
        public void SetScissor(in RhiScissorRect scissor) { }
        public void SetPipeline(RhiPipelineHandle pipeline) { }
        public void SetStencilReference(uint reference) { }
        public void SetBlendConstant(Color4 factor) { }
        public void SetShaderConstants(uint group, uint binding, ReadOnlySpan<uint> values) { }
        public void SetShaderBuffer(uint group, uint binding, RhiBindingKind kind, RhiBufferHandle buffer, ulong offsetBytes = 0) { }
        public void SetShaderTexture(uint group, uint binding, RhiTextureHandle texture, bool writable = false) { }
        public void SetShaderSampler(uint group, uint binding, RhiBindingSamplerType sampler) { }
        public void SetRootConstants(uint rootSlot, ReadOnlySpan<uint> values) { }
        public void SetConstantBuffer(uint rootSlot, RhiBufferHandle buffer, ulong offsetBytes = 0) { }
        public void SetShaderResourceBuffer(uint rootSlot, RhiBufferHandle buffer, ulong offsetBytes = 0) { }
        public void SetUnorderedAccessBuffer(uint rootSlot, RhiBufferHandle buffer, ulong offsetBytes = 0) { }
        public void SetTexture(uint slot, RhiTextureHandle texture) { }
        public void SetVertexBuffer(uint slot, RhiBufferHandle buffer, uint strideBytes, uint offsetBytes = 0) { }
        public void SetIndexBuffer(RhiBufferHandle buffer, RhiFormat format = RhiFormat.R32_UInt, uint offsetBytes = 0) { }
        public void DrawIndexedInstanced(uint indexCount, uint instanceCount = 1, uint startIndex = 0, int baseVertex = 0, uint startInstance = 0) { }
        public void DrawInstanced(uint vertexCount, uint instanceCount = 1, uint startVertex = 0, uint startInstance = 0) { }
        public void DrawIndexedIndirect(RhiBufferHandle argsBuffer, uint maxCommandCount, uint argsOffsetBytes = 0) { }
        public void DrawIndirect(RhiBufferHandle argsBuffer, uint maxCommandCount = 1, uint argsOffsetBytes = 0) { }
        public void Dispatch(uint groupCountX, uint groupCountY, uint groupCountZ) => DirectDispatchCount++;
        public void DispatchIndirect(RhiBufferHandle argsBuffer, uint argsOffsetBytes = 0)
        {
            if (TrackAllocations)
            {
                IndirectDispatches.Add((argsBuffer, argsOffsetBytes));
            }
        }
        public void CopyBuffer(RhiBufferHandle dst, ulong dstOffset, RhiBufferHandle src, ulong srcOffset, ulong sizeBytes) { }
        public void CopyTexture(RhiTextureHandle dst, RhiTextureHandle src) { }
        public void CopyTextureRegion(RhiTextureHandle dst, uint dstX, uint dstY, RhiTextureHandle src, uint srcX, uint srcY, uint width, uint height) { }
    }
}
