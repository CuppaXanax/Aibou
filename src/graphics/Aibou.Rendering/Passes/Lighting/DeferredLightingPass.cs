using System.Runtime.InteropServices;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Shaders.BuiltIn;
using Aibou.Rhi;
using Aibou.Shaders;

namespace Aibou.Rendering.Passes;

internal sealed class DeferredLightingPass : IRenderPass, IManagedPipelinePass
{
    internal static readonly string[] MaterialTargets = ["GBufferBaseMetal", "GBufferViewRoughness", "GBufferIncident"];
    private readonly RenderGraphResourceId[] _inputs = new RenderGraphResourceId[MaterialTargets.Length + 1];
    private RenderGraphResourceId _hdr;
    private IRhiDevice? _device;
    private RhiPipelineHandle _pipeline;

    public string Name => nameof(DeferredLightingPass);
    public RenderPassStage Stage => RenderPassStage.Geometry;
    public int Order => 1;

    public void Setup(RenderGraphBuilder builder)
    {
        _hdr = builder.FindTexture("HdrColor");
        builder.UseTexture(_hdr, RhiResourceState.RenderTarget);
        for (int i = 0; i < _inputs.Length; i++)
        {
            _inputs[i] = builder.FindTexture(i == 0 ? "NormalDepth" : MaterialTargets[i - 1]);
            builder.UseTexture(_inputs[i], RhiResourceState.ShaderResource);
        }
    }

    public void Initialize(RendererSubsystem renderer)
    {
        var device = renderer.RhiDevice;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("Deferred lighting requires a compiler.");
        var requests = RendererBuiltInShaderRequests.DeferredLighting(device.ShaderTarget);
        var pipeline = device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = compiler.Compile(requests[0]).Bytecode,
            PixelShaderBytecode = compiler.Compile(requests[1]).Bytecode,
            VertexEntryPoint = requests[0].EntryPoint,
            PixelEntryPoint = requests[1].EntryPoint,
            VertexLayout = [],
            ColorTargetFormats = [RhiFormat.R16G16B16A16_Float],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
            BlendMode = RhiBlendMode.Additive,
            BindingModel = RhiBindingModel.Fullscreen,
            DebugName = Name
        });
        Dispose();
        _device = device;
        _pipeline = pipeline;
    }

    public void Execute(RenderGraphContext context)
    {
        var cmd = context.CommandList;
        uint width = context.RenderWidth;
        uint height = context.RenderHeight;
        cmd.SetRenderTargets([context.GetTexture(_hdr)]);
        cmd.SetViewport(new RhiViewport(0, 0, width, height));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)width, (int)height));
        cmd.SetPipeline(_pipeline);
        var direction = -context.Scene.SunLight.Direction;
        var data = new DeferredLightingShader.Parameters
        {
            Light = new Float4(direction.X, direction.Y, direction.Z, 0f)
        };
        var constants = MemoryMarshal.Cast<DeferredLightingShader.Parameters, uint>(MemoryMarshal.CreateSpan(ref data, 1));
        for (int i = 0; i < _inputs.Length; i++)
        {
            var texture = context.GetTexture(_inputs[i]);
            cmd.SetTexture((uint)i, texture);
            constants[i] = context.Renderer.RhiDevice.GetBindlessIndex(texture).Index;
        }
        cmd.SetRootConstants(0, constants);
        cmd.DrawInstanced(3);
        context.Renderer.IncrementDrawCalls();
    }

    public void Dispose()
    {
        _device?.DestroyPipeline(_pipeline);
        _device = null;
    }
}
