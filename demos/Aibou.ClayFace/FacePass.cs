using System.Runtime.InteropServices;
using Aibou.Rendering;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace ClayFace;

sealed class FacePass : IRenderPass, IDisposable
{
    readonly IRhiDevice device;
    readonly RhiPipelineHandle pipeline;
    RenderGraphResourceId target;

    public string Name => "Sprout";
    public RenderPassStage Stage => RenderPassStage.Overlay;
    public RenderPassScope Scope => RenderPassScope.AfterViews;
    public int Order => -1;

    public FacePass(IRhiDevice device, IShaderCompiler compiler)
    {
        this.device = device;
        var vs = Face.Module.CompileShader(device, compiler, nameof(Face.FaceVS));
        var ps = Face.Module.CompileShader(device, compiler, nameof(Face.FacePS));
        pipeline = device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = vs.Bytecode,
            PixelShaderBytecode = ps.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [device.BackBufferFormat],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
            BindingModel = RhiBindingModel.Post,
            VertexEntryPoint = nameof(Face.FaceVS),
            PixelEntryPoint = nameof(Face.FacePS),
            DebugName = Name
        });
    }

    public void Setup(RenderGraphBuilder builder)
    {
        target = builder.FindTexture("BackBuffer");
        builder.UseTexture(target, RhiResourceState.RenderTarget);
    }

    public void Execute(RenderGraphContext context)
    {
        var cmd = context.CommandList;
        cmd.SetRenderTargets([context.GetTexture(target)]);
        cmd.SetViewport(new RhiViewport(0, 0, Program.Width, Program.Height));
        cmd.SetScissor(new RhiScissorRect(0, 0, Program.Width, Program.Height));
        cmd.SetPipeline(pipeline);
        cmd.SetRootConstants(0, MemoryMarshal.Cast<Face.Pose, uint>(MemoryMarshal.CreateReadOnlySpan(ref Face.C, 1)));
        cmd.DrawInstanced(3);
    }

    public void Dispose() => device.DestroyPipeline(pipeline);
}
