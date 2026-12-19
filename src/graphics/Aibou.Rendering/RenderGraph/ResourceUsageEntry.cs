using Aibou.Rhi;

namespace Aibou.Rendering.RenderGraph;

internal struct ResourceUsageEntry
{
    public int PassIndex;
    public int ResourceIndex;
    public int ViewIndex;
    public RhiResourceState DesiredState;
}
