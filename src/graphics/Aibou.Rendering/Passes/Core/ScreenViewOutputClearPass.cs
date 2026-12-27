using Aibou.Core.Math;
using Aibou.Rendering.RenderGraph;
using Aibou.RHI;

namespace Aibou.Rendering.Passes;

internal sealed class ScreenViewOutputClearPass(Color4 clearColor) : IRenderPass
{
    private RenderGraphResourceId _backBuffer;

    public string Name => "ScreenViewOutputClearPass";
    public RenderPassStage Stage => RenderPassStage.Overlay;
    public int Order => -101;
    public RenderPassScope Scope => RenderPassScope.AfterViews;

    public void Setup(RenderGraphBuilder builder)
    {
        _backBuffer = builder.FindTexture("BackBuffer", -1);
        builder.UseTexture(_backBuffer, RHIResourceState.RenderTarget);
    }

    public void Execute(RenderGraphContext context)
    {
        RHITextureHandle target = context.GetTexture(_backBuffer);
        if (target.IsValid)
        {
            context.CommandList.SetRenderTargets([target]);
            context.CommandList.ClearRenderTarget(target, clearColor);
        }
    }
}
