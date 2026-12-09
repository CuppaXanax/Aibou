using Aibou.Rhi;

namespace Aibou.Rendering.RenderGraph;

public enum RenderPassStage : int
{
    Shadow = 0,
    Geometry = 100,
    Lighting = 200,
    PostProcess = 300,
    Overlay = 400
}
