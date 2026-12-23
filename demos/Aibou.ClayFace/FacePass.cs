using Aibou.Rendering;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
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
        pipeline = ShaderPipelineFactory.CreateGraphics(device, compiler, Face.Module, Face.Pass, desc => desc with
        {
            VertexLayout = [],
            ColorTargetFormats = [device.BackBufferFormat],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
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
        Face.Pose pose = Face.C;
        Face.Bindings.SetC(cmd, in pose);
        cmd.DrawInstanced(3);
    }

    public void Dispose() => device.DestroyPipeline(pipeline);
}
