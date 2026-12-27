using Aibou.Rendering.RenderGraph;
using Aibou.RHI;

namespace Aibou.Rendering.Passes;

/// <summary>Stores the bounded HDR feedback result for the next frame when recursive trails are enabled.</summary>
internal sealed class RetroFeedbackHistoryPass(RenderScene scene) : IRenderPass
{
    public RenderPassScope Scope => RenderPassScope.PerView;

    private RenderGraphResourceId _glow;
    private RenderGraphResourceId _current;

    /// <inheritdoc />
    public string Name => "RetroFeedbackHistoryPass";
    /// <inheritdoc />
    public RenderPassStage Stage => RenderPassStage.PostProcess;
    /// <inheritdoc />
    public int Order => -9;

    /// <inheritdoc />
    public void Setup(RenderGraphBuilder builder)
    {
        if (!scene.RetroFeedbackRecursive)
        {
            return;
        }

        _glow = builder.FindTexture("RetroGlow");
        _current = builder.FindTexture("RetroColor");
        builder.CopyTexture(_glow, _current);
    }

    /// <inheritdoc />
    public void Execute(RenderGraphContext ctx) { }
}
