using System.Runtime.InteropServices;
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
        var vs = compiler.Compile(new ShaderCompileRequest("SproutVS", Face.Hlsl, "FaceVS", ShaderStage.Vertex));
        var ps = compiler.Compile(new ShaderCompileRequest("SproutPS", Face.Hlsl, "FacePS", ShaderStage.Pixel));
        pipeline = device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = vs.Bytecode,
            PixelShaderBytecode = ps.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [device.BackBufferFormat],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
            BindingModel = RhiBindingModel.Post,
            VertexEntryPoint = "FaceVS",
            PixelEntryPoint = "FacePS",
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
