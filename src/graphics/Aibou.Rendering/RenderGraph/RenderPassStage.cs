using Aibou.Rhi;

namespace Aibou.Rendering.RenderGraph;

/// <summary>Specifies render pass stage values.</summary>
public enum RenderPassStage : int
{
    /// <summary>The shadow option.</summary>
    Shadow = 0,
    /// <summary>The geometry option.</summary>
    Geometry = 100,
    /// <summary>The lighting option.</summary>
    Lighting = 200,
    /// <summary>The post process option.</summary>
    PostProcess = 300,
    /// <summary>The overlay option.</summary>
    Overlay = 400
}
