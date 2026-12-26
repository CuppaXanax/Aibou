using Aibou.Rendering.Lighting;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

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
        ctx.CommandList.SetViewport(new RhiViewport(0, 0, ctx.PostWidth, ctx.PostHeight));
        ctx.CommandList.SetScissor(new RhiScissorRect(0, 0, (int)ctx.PostWidth, (int)ctx.PostHeight));
    }

    internal static RhiPipelineHandle CreatePipeline(
        IRhiDevice device,
        ShaderCompileResult vs,
        ShaderCompileResult ps,
        RhiFormat targetFormat,
        string name,
        string vsEntry,
        string psEntry) => device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
    {
        VertexShaderBytecode = vs.Bytecode,
        PixelShaderBytecode = ps.Bytecode,
        VertexLayout = [],
        ColorTargetFormats = [targetFormat],
        DepthMode = RhiDepthMode.Disabled,
        CullMode = RhiCullMode.None,
        BindingModel = RhiBindingModel.Post,
        VertexEntryPoint = vsEntry,
        PixelEntryPoint = psEntry,
        DebugName = name
    });

    internal static void DestroyPipeline(ref RhiPipelineHandle pipeline, ref IRhiDevice? device)
    {
        if (device is not null && pipeline.IsValid)
        {
            device.DestroyPipeline(pipeline);
        }
        pipeline = RhiPipelineHandle.Invalid;
        device = null;
    }
}
