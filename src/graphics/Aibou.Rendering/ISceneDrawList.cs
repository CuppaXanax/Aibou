using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering;

/// <summary>
/// Public scene draw dispatch contract exposed on <see cref="RenderGraphContext.SceneDraws"/> so custom and plugin
/// <see cref="IRenderPass"/> implementations can submit frustum-culled, LOD-selected, batched, and skinned scene geometry
/// without depending on internal renderer dispatchers.
/// </summary>
public interface ISceneDrawList
{
    /// <summary>Draws opaque or depth-only scene geometry visible to <paramref name="view"/> matching <paramref name="filter"/>.</summary>
    /// <param name="context">Active render graph execution context.</param>
    /// <param name="view">Camera view and projection parameters.</param>
    /// <param name="filter">Declarative draw filter and pass mode.</param>
    void DrawView(RenderGraphContext context, in RenderView view, in SceneDrawFilter filter);

    /// <summary>Draws back-to-front sorted transparent scene geometry visible to <paramref name="view"/>.</summary>
    /// <param name="context">Active render graph execution context.</param>
    /// <param name="view">Camera view and projection parameters.</param>
    /// <param name="viewBit">Bitmask identifying the active render view (defaults to <c>1u</c>).</param>
    void DrawTransparent(RenderGraphContext context, in RenderView view, uint viewBit = 1u);

    /// <summary>Draws the 4-cascade directional sun shadow map atlas into <paramref name="shadowDepth"/>.</summary>
    /// <param name="context">Active render graph execution context.</param>
    /// <param name="shadowDepth">Destination shadow depth atlas texture.</param>
    /// <param name="tileSize">Width and height of each cascade tile in texels.</param>
    void DrawShadowCascades(RenderGraphContext context, RhiTextureHandle shadowDepth, uint tileSize);

    /// <summary>Draws active local spot-light shadow maps into <paramref name="localShadowAtlas"/>.</summary>
    /// <param name="context">Active render graph execution context.</param>
    /// <param name="localShadowAtlas">Destination local shadow atlas texture.</param>
    /// <param name="atlasSize">Full atlas width and height in texels.</param>
    void DrawLocalShadows(RenderGraphContext context, RhiTextureHandle localShadowAtlas, uint atlasSize);
}
