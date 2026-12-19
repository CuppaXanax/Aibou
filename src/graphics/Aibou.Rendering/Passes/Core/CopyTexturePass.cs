using Aibou.Rendering.RenderGraph;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Copies one <see cref="RenderGraph"/> texture resource into another with automatic <c>CopySrc</c>/<c>CopyDst</c> barrier synthesis.
/// </summary>
public sealed class CopyTexturePass : IRenderPass
{
    RenderPassScope IRenderPass.Scope => RenderPassScope.PerView;

    private readonly string _sourceName;
    private readonly string _destinationName;

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public RenderPassStage Stage { get; }

    /// <inheritdoc />
    public int Order { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="CopyTexturePass"/> class.
    /// </summary>
    /// <param name="sourceName">The logical name of the source texture in the <see cref="RenderGraph"/>.</param>
    /// <param name="destinationName">The logical name of the destination texture in the <see cref="RenderGraph"/>.</param>
    /// <param name="stage">The <see cref="RenderPassStage"/> during which the copy executes.</param>
    /// <param name="order">Optional ordering tie-breaker within <paramref name="stage"/>.</param>
    /// <param name="name">Optional diagnostic pass name.</param>
    public CopyTexturePass(
        string sourceName,
        string destinationName,
        RenderPassStage stage,
        int order = 0,
        string? name = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceName);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationName);
        _sourceName = sourceName;
        _destinationName = destinationName;
        Stage = stage;
        Order = order;
        Name = name ?? $"CopyTexture({sourceName}->{destinationName})";
    }

    /// <inheritdoc />
    public void Setup(RenderGraphBuilder builder)
    {
        RenderGraphResourceId src = builder.FindTexture(_sourceName);
        RenderGraphResourceId dst = builder.FindTexture(_destinationName);
        if (src.IsValid && dst.IsValid)
        {
            builder.CopyTexture(src, dst);
        }
    }

    /// <inheritdoc />
    public void Execute(RenderGraphContext context)
    {
        // Copy operation and CopySrc/CopyDst barriers are synthesized and executed by RenderGraph.
    }
}
