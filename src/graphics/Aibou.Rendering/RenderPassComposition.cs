using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Passes;

namespace Aibou.Rendering;

internal readonly record struct RenderPassComposition(
    RenderPassRecipe Recipe,
    RayTracingSceneCache? RayTracingScene);
