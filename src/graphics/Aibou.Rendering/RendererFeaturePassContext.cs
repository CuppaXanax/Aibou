using Aibou.Rendering.RenderGraph;
using Aibou.RHI;

namespace Aibou.Rendering;

/// <summary>Provides a feature the renderer services and pass recipe during renderer initialization.</summary>
public sealed class RendererFeaturePassContext
{
    private readonly RenderPassRecipe _recipe;

    /// <summary>Gets the renderer being configured.</summary>
    public RendererSubsystem Renderer { get; }
    /// <summary>Gets the renderer options used to create the renderer.</summary>
    public RendererOptions Options => Renderer.Options;
    /// <summary>Gets the renderer's RHI device.</summary>
    public IRHIDevice Device => Renderer.RHIDevice;
    /// <summary>Gets the renderer's shader compiler, or null when shader compilation is unavailable.</summary>
    public IShaderCompiler? ShaderCompiler => Renderer.Compiler;

    internal RendererFeaturePassContext(RendererSubsystem renderer, RenderPassRecipe recipe)
    {
        Renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
        _recipe = recipe ?? throw new ArgumentNullException(nameof(recipe));
    }

    /// <summary>Adds a feature-owned pass to the end of the render-pass recipe.</summary>
    public void AddPass(IRenderPass pass) => _recipe.Add(pass);

    /// <summary>Adds a feature-owned pass to a named render-pass phase.</summary>
    public void AddPass(string phase, IRenderPass pass) => _recipe.Add(phase, pass);
}
