using Aibou.RHI;

namespace Aibou.Rendering.Passes;

internal static class ScenePipelineVertexLayout
{
    internal static RHIVertexElement[] Create()
    {
        return new RHIVertexElement[]
        {
            new("POSITION", 0, RHIVertexFormat.Float3, 0, Location: 0),
            new("NORMAL", 0, RHIVertexFormat.Float3, 12, Location: 1),
            new("TEXCOORD", 0, RHIVertexFormat.Float2, 24, Location: 2),
            new("TANGENT", 0, RHIVertexFormat.Float4, 32, Location: 3),
            new("BLENDINDICES", 0, RHIVertexFormat.UInt4, 48, Location: 4),
            new("BLENDWEIGHT", 0, RHIVertexFormat.Float4, 64, Location: 5),
            new("COLOR", 0, RHIVertexFormat.Float4, 80, Location: 6),
            new("TEXCOORD", 1, RHIVertexFormat.Float2, 96, Location: 7)
        };
    }
}
