using Aibou.Rendering.Lighting;
using Aibou.Rendering.RenderGraph;
using Aibou.RHI;

namespace Aibou.Rendering.Passes;

internal static class SmaaRenderPassUtilities
{
    internal static RenderGraphResourceId FindLdrSource(RenderGraphBuilder builder)
    {
        RenderGraphResourceId source = builder.FindTexture("CustomPostAfterTonemapping");
        return source.IsValid ? source : builder.FindTexture("LdrTarget");
    }

    internal static bool IsEnabled(RenderGraphContext ctx) =>
        ctx.Renderer.Options.DebugView == LightingDebugView.None &&
        ctx.Scene.RetroDitherLevels <= 0f && ctx.Scene.OutputEncoding == OutputEncoding.Srgb;

    internal static void SetViewport(RenderGraphContext ctx)
    {
        ctx.CommandList.SetViewport(new RHIViewport(0, 0, ctx.PostWidth, ctx.PostHeight));
        ctx.CommandList.SetScissor(new RHIScissorRect(0, 0, (int)ctx.PostWidth, (int)ctx.PostHeight));
    }

    internal static RHIPipelineHandle CreatePipeline(
        IRHIDevice device,
        ShaderCompileResult vs,
        ShaderCompileResult ps,
        RHIFormat targetFormat,
        string name,
        string vsEntry,
        string psEntry) => device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
    {
        VertexShaderBytecode = vs.Bytecode,
        PixelShaderBytecode = ps.Bytecode,
        VertexLayout = [],
        ColorTargetFormats = [targetFormat],
        DepthMode = RHIDepthMode.Disabled,
        CullMode = RHICullMode.None,
        BindingModel = RHIBindingModel.Post,
        VertexEntryPoint = vsEntry,
        PixelEntryPoint = psEntry,
        DebugName = name
    });

    internal static void DestroyPipeline(ref RHIPipelineHandle pipeline, ref IRHIDevice? device)
    {
        if (device is not null && pipeline.IsValid)
        {
            device.DestroyPipeline(pipeline);
        }
        pipeline = RHIPipelineHandle.Invalid;
        device = null;
    }
}
