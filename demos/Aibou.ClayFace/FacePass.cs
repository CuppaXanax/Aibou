using Aibou.Rendering;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Samples.Materials;

namespace ClayFace;

sealed class FacePass : IRenderPass, IDisposable
{
    readonly IRhiDevice device;
    readonly RhiPipelineHandle pipeline;
    readonly RhiTextureHandle impressions;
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
        const uint size = ClayPrints.Size;
        impressions = device.CreateTexture(new RhiTextureDesc(size, size, RhiFormat.R8G8B8A8_UNorm,
            RhiTextureUsage.ShaderResource | RhiTextureUsage.CopyDst, DebugName: "Clay impressions"));
        device.UploadTexture2D(impressions, ClayPrints.Generate(), size, size);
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
        Face.Bindings.SetImpressions(cmd, impressions);
        cmd.DrawInstanced(3);
    }

    public void Dispose()
    {
        device.DestroyPipeline(pipeline);
        device.DestroyTexture(impressions);
    }
}
