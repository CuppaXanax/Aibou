using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

internal sealed class DynamicLightingPass : IRenderPass, IManagedPipelinePass
{
    private const int Slots = RendererResourceSet.FrameSlotCount;
    private readonly RhiBufferHandle[] _uploads = new RhiBufferHandle[RenderScene.MaxViews * Slots];
    private readonly ulong[] _sizes = new ulong[RenderScene.MaxViews * Slots];
    private readonly uint[] _resetVersions = new uint[RenderScene.MaxViews];
    private readonly ulong[] _lastFrames = new ulong[RenderScene.MaxViews];
    private RenderGraphResourceId _normalDepth;
    private RenderGraphResourceId _hdr;
    private IRhiDevice? _device;
    private RhiPipelineHandle _pipeline;

    public string Name => nameof(DynamicLightingPass);
    public RenderPassStage Stage => RenderPassStage.Lighting;
    public RenderPassScope Scope => RenderPassScope.PerView;
    public int Order => 23;

    public void Setup(RenderGraphBuilder builder)
    {
        _normalDepth = builder.FindTexture("NormalDepth");
        _hdr = builder.FindTexture("HdrColor");
        builder.UseTexture(_normalDepth, RhiResourceState.ShaderResource);
        builder.UseTexture(_hdr, RhiResourceState.UnorderedAccess);
    }

    public void Initialize(RendererSubsystem renderer)
    {
        var device = renderer.RhiDevice;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        var cs = DynamicLightingShader.Module.CompileShader(device, compiler,
            DynamicLightingShader.Entries.DynamicLightingCS, "AibouDynamicLightingCS");
        var pipeline = device.CreateComputePipeline(new RhiComputePipelineDesc
        {
            ComputeShaderBytecode = cs.Bytecode,
            EntryPoint = "DynamicLightingCS",
            DebugName = "DynamicLightingCSO"
        });
        Dispose();
        _device = device;
        _pipeline = pipeline;
    }

    public void Execute(RenderGraphContext ctx)
    {
        int view = Math.Max(0, ctx.ViewIndex);
        var lighting = ctx.Scene.GetDynamicLighting(view);
        if (lighting is null)
        {
            return;
        }

        bool cut = _resetVersions[view] != ctx.Scene.MotionHistoryResetVersion || _lastFrames[view] + 1 != ctx.FrameIndex;
        lighting.Render(ctx.Scene.Camera, cut);
        _lastFrames[view] = ctx.FrameIndex;
        _resetVersions[view] = ctx.Scene.MotionHistoryResetVersion;

        int slot = view * Slots + (int)(ctx.FrameIndex % Slots);
        ulong bytes = (ulong)lighting.Packed.Length * 16;
        var device = ctx.Device;
        if (_sizes[slot] < bytes)
        {
            var upload = device.CreateBuffer(new RhiBufferDesc(bytes, RhiBufferUsage.ShaderResource,
                RhiHeapType.Upload, 16, "DynamicLightingData"));
            if (_uploads[slot].IsValid)
            {
                device.DestroyBuffer(_uploads[slot]);
            }
            _uploads[slot] = upload;
            _sizes[slot] = bytes;
        }
        device.UploadBufferData<Vector4>(_uploads[slot], lighting.Packed);
        var constants = new DynamicLightingShader.ConstantsData
        {
            Width = ctx.RenderWidth,
            Height = ctx.RenderHeight,
            InputWidth = (uint)lighting.Width,
            InputHeight = (uint)lighting.Height,
            DataIndex = device.GetBindlessIndex(_uploads[slot]).Index,
            NormalDepthIndex = device.GetBindlessIndex(ctx.GetTexture(_normalDepth)).Index,
            ResultIndex = device.GetBindlessUavIndex(ctx.GetTexture(_hdr)).Index,
            Intensity = 1f
        };
        ctx.CommandList.SetPipeline(_pipeline);
        ctx.CommandList.SetRootConstants(0, MemoryMarshal.Cast<DynamicLightingShader.ConstantsData, uint>(
            MemoryMarshal.CreateReadOnlySpan(ref constants, 1)));
        ctx.CommandList.Dispatch((ctx.RenderWidth + 7) / 8, (ctx.RenderHeight + 7) / 8, 1);
    }

    public void Dispose()
    {
        if (_device is not { } device)
        {
            return;
        }
        foreach (var buffer in _uploads)
        {
            if (buffer.IsValid)
            {
                device.DestroyBuffer(buffer);
            }
        }
        Array.Clear(_uploads);
        Array.Clear(_sizes);
        device.DestroyPipeline(_pipeline);
        _pipeline = default;
        _device = null;
    }
}
