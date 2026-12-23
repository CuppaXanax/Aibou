using Aibou.Core.Math;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Clears the active renderer back-buffer target when default 3D passes are disabled.
/// </summary>
public sealed class BackBufferClearPass : IRenderPass
{
    private readonly Color4 _clearColor;
    private RenderGraphResourceId _backBuffer;

    /// <summary>
    /// Initializes a new instance of the <see cref="BackBufferClearPass"/> class.
    /// </summary>
    /// <param name="clearColor">The RGBA clear color applied to the back buffer each frame.</param>
    public BackBufferClearPass(Color4 clearColor)
    {
        _clearColor = clearColor;
    }

    /// <inheritdoc />
    public string Name => "BackBufferClearPass";

    /// <inheritdoc />
    public RenderPassStage Stage => RenderPassStage.Shadow;

    /// <inheritdoc />
    public RenderPassScope Scope => RenderPassScope.PerView;

    /// <inheritdoc />
    public void Setup(RenderGraphBuilder builder)
    {
        _backBuffer = builder.FindTexture("BackBuffer");
        builder.UseTexture(_backBuffer, RhiResourceState.RenderTarget);
    }

    /// <inheritdoc />
    public void Execute(RenderGraphContext context)
    {
        RhiTextureHandle backBuffer = context.GetTexture(_backBuffer);
        if (!backBuffer.IsValid)
        {
            return;
        }

        context.CommandList.SetRenderTargets([backBuffer]);
        context.CommandList.ClearRenderTarget(backBuffer, _clearColor);
    }
}
