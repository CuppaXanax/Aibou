using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

internal static class ScenePipelineVertexLayout
{
    internal static RhiVertexElement[] Create()
    {
        return new RhiVertexElement[]
        {
            new("POSITION", 0, RhiVertexFormat.Float3, 0, Location: 0),
            new("NORMAL", 0, RhiVertexFormat.Float3, 12, Location: 1),
            new("TEXCOORD", 0, RhiVertexFormat.Float2, 24, Location: 2),
            new("TANGENT", 0, RhiVertexFormat.Float4, 32, Location: 3),
            new("BLENDINDICES", 0, RhiVertexFormat.UInt4, 48, Location: 4),
            new("BLENDWEIGHT", 0, RhiVertexFormat.Float4, 64, Location: 5),
            new("COLOR", 0, RhiVertexFormat.Float4, 80, Location: 6),
            new("TEXCOORD", 1, RhiVertexFormat.Float2, 96, Location: 7)
        };
    }
}
