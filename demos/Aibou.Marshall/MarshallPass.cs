using Aibou.Samples.Materials;
using Aibou.Rendering;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.RHI;

namespace MarshallDemo;

sealed class MarshallPass : IRenderPass, IDisposable
{
    readonly IRHIDevice device;
    readonly RHIPipelineHandle pipeline;
    readonly RHITextureHandle prints;
    RenderGraphResourceId target;

    public string Name => "Marshall";
    public RenderPassStage Stage => RenderPassStage.Overlay;
    public RenderPassScope Scope => RenderPassScope.AfterViews;
    public int Order => -1;

    public MarshallPass(IRHIDevice device, IShaderCompiler compiler)
    {
        this.device = device;
        pipeline = ShaderPipelineFactory.CreateGraphics(device, compiler, Marshall.Module, Marshall.Pass, desc => desc with
        {
            VertexLayout = [],
            ColorTargetFormats = [device.BackBufferFormat],
            DepthMode = RHIDepthMode.Disabled,
            CullMode = RHICullMode.None,
            DebugName = Name
        });
        const uint size = ClayPrints.Size;
        prints = device.CreateTexture(new RHITextureDesc(size, size, RHIFormat.R8G8B8A8_UNorm,
            RHITextureUsage.ShaderResource | RHITextureUsage.CopyDst, DebugName: "Clay fingerprints"));
        device.UploadTexture2D(prints, ClayPrints.Generate(), size, size);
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
        Marshall.Pose pose = Marshall.C;
        Marshall.Bindings.SetC(cmd, in pose);
        Marshall.Bindings.SetPrints(cmd, prints);
        cmd.DrawInstanced(3);
    }

    public void Dispose()
    {
        device.DestroyPipeline(pipeline);
        device.DestroyTexture(prints);
    }
}
