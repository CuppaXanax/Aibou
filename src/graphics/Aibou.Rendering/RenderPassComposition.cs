using Aibou.Rendering.Passes;
using Aibou.Rendering.RenderGraph;

namespace Aibou.Rendering;

internal readonly record struct RenderPassComposition(
    RenderPassRecipe Recipe,
    RayTracingSceneCache? RayTracingScene);
