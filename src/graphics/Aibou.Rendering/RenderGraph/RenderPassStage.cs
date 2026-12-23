namespace Aibou.Rendering.RenderGraph;

/// <summary>Groups passes into broad execution bands, not GPU shader stages.</summary>
/// <remarks>
/// Within a scope the graph sorts by stage, then <see cref="IRenderPass.Order"/>, then registration order.
/// Use an existing band and a relative order for a new effect. Declare resource usage in <see cref="IRenderPass.Setup"/>.
/// </remarks>
public enum RenderPassStage : int
{
    /// <summary>Early work such as shadow maps and clearing the back buffer.</summary>
    Shadow = 0,
    /// <summary>Depth and scene geometry.</summary>
    Geometry = 100,
    /// <summary>Lighting and shading of scene data.</summary>
    Lighting = 200,
    /// <summary>Effects applied to the rendered image.</summary>
    PostProcess = 300,
    /// <summary>Final composition, including HUD and UI drawing.</summary>
    Overlay = 400
}
