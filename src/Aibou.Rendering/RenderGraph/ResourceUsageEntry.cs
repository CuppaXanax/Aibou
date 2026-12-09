using Aibou.Rhi;

namespace Aibou.Rendering.RenderGraph;

internal struct ResourceUsageEntry
{
    public int PassIndex;
    public int ResourceIndex;
    public RhiResourceState DesiredState;
}
