using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Samples.ReferenceApp;

/// <summary>
/// Demonstrates an application-defined <see cref="IRenderPass"/> executed during <see cref="RenderPassStage.Overlay"/>.
/// </summary>
public sealed class CustomOverlayRenderPass : IRenderPass
{
    private RenderGraphResourceId _backBuffer;
    public int ExecutedFrames { get; private set; }

    public string Name => "AppCustomOverlayPass";
    public RenderPassStage Stage => RenderPassStage.Overlay;

    public void Setup(RenderGraphBuilder builder)
    {
        _backBuffer = builder.FindTexture("BackBuffer");
        builder.UseTexture(_backBuffer, RhiResourceState.RenderTarget);
    }

    public void Execute(RenderGraphContext context)
    {
        _ = context.GetTexture(_backBuffer);
        ExecutedFrames++;
    }
}
