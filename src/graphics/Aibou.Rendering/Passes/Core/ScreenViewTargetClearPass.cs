using Aibou.Core.Math;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

internal sealed class ScreenViewTargetClearPass(Color4 clearColor) : IRenderPass, IAsyncComputeIndependentPass
{
    private RenderGraphResourceId _backBuffer;

    public string Name => "ScreenViewTargetClearPass";
    public RenderPassStage Stage => RenderPassStage.Shadow;
    public int Order => int.MinValue + 1;
    public RenderPassScope Scope => RenderPassScope.PerView;
    public bool CanRecordConcurrently => true;

    public void Setup(RenderGraphBuilder builder)
    {
        _backBuffer = builder.FindTexture("BackBuffer");
        builder.UseTexture(_backBuffer, RhiResourceState.RenderTarget);
    }

    public void Execute(RenderGraphContext context)
    {
        RhiTextureHandle target = context.GetTexture(_backBuffer);
        if (target.IsValid)
        {
            context.CommandList.SetRenderTargets([target]);
            context.CommandList.ClearRenderTarget(target, clearColor);
        }
    }
}
