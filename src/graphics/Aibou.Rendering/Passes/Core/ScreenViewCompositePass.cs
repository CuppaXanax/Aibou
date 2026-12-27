using Aibou.Rendering.RenderGraph;
using Aibou.RHI;

namespace Aibou.Rendering.Passes;

internal sealed class ScreenViewCompositePass(RendererSubsystem renderer) : IRenderPass
{
    public string Name => "ScreenViewCompositePass";
    public RenderPassStage Stage => RenderPassStage.Overlay;
    public int Order => -100;
    public RenderPassScope Scope => RenderPassScope.AfterViews;

    public void Setup(RenderGraphBuilder builder)
    {
        RenderGraphResourceId backBuffer = builder.FindTexture("BackBuffer", -1);
        builder.UseTexture(backBuffer, RHIResourceState.CopyDest);
        for (int i = 0; i < renderer.ScreenViews.Count; i++)
        {
            if (!renderer.ScreenViews[i].Enabled)
            {
                continue;
            }

            RenderGraphResourceId viewTarget = builder.FindTexture("BackBuffer", i);
            builder.UseTexture(viewTarget, RHIResourceState.CopySource);
        }
    }

    public void Execute(RenderGraphContext context)
    {
        RHITextureHandle backBuffer = context.GetTexture("BackBuffer", -1);
        if (!backBuffer.IsValid)
        {
            return;
        }

        for (int i = 0; i < renderer.ScreenViews.Count; i++)
        {
            ScreenView view = renderer.ScreenViews[i];
            if (!view.Enabled)
            {
                continue;
            }

            System.Drawing.Rectangle rect = view.GetPixelRect(context.Width, context.Height);
            if (rect.Width <= 0 || rect.Height <= 0)
            {
                continue;
            }

            RHITextureHandle source = context.GetTexture("BackBuffer", i);
            if (!source.IsValid)
            {
                continue;
            }

            context.CommandList.CopyTextureRegion(
                backBuffer,
                (uint)rect.Left,
                (uint)rect.Top,
                source,
                0,
                0,
                (uint)rect.Width,
                (uint)rect.Height);
        }
    }
}
