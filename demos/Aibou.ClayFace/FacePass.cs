using Aibou.Rendering;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.Samples.Materials;

namespace ClayFace;

sealed class FacePass : IRenderPass, IDisposable
{
    readonly IRHIDevice device;
    readonly RHIPipelineHandle pipeline;
    readonly RHITextureHandle impressions;
    RenderGraphResourceId target;

    public string Name => "Sprout";
    public RenderPassStage Stage => RenderPassStage.Overlay;
    public RenderPassScope Scope => RenderPassScope.AfterViews;
    public int Order => -1;

    public FacePass(IRHIDevice device, IShaderCompiler compiler)
    {
        this.device = device;
        pipeline = ShaderPipelineFactory.CreateGraphics(device, compiler, Face.Module, Face.Pass, desc => desc with
        {
            VertexLayout = [],
            ColorTargetFormats = [device.BackBufferFormat],
            DepthMode = RHIDepthMode.Disabled,
            CullMode = RHICullMode.None,
            DebugName = Name
        });
        const uint size = ClayPrints.Size;
        impressions = device.CreateTexture(new RHITextureDesc(size, size, RHIFormat.R8G8B8A8_UNorm,
            RHITextureUsage.ShaderResource | RHITextureUsage.CopyDst, DebugName: "Clay impressions"));
        device.UploadTexture2D(impressions, ClayPrints.Generate(), size, size);
    }

    public void Setup(RenderGraphBuilder builder)
    {
        target = builder.FindTexture("BackBuffer");
        builder.UseTexture(target, RHIResourceState.RenderTarget);
    }

    public void Execute(RenderGraphContext context)
    {
        var cmd = context.CommandList;
        cmd.SetRenderTargets([context.GetTexture(target)]);
        cmd.SetViewport(new RHIViewport(0, 0, Program.Width, Program.Height));
        cmd.SetScissor(new RHIScissorRect(0, 0, Program.Width, Program.Height));
        cmd.SetPipeline(pipeline);
        Face.Pose pose = Face.C;
        Face.Bindings.SetC(cmd, in pose);
        Face.Bindings.SetImpressions(cmd, impressions);
        cmd.DrawInstanced(3);
    }

    public void Dispose()
    {
        device.DestroyPipeline(pipeline);
        device.DestroyTexture(impressions);
    }
}
