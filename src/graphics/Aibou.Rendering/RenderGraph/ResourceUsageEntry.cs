using Aibou.RHI;

namespace Aibou.Rendering.RenderGraph;

internal struct ResourceUsageEntry
{
    public int PassIndex;
    public int ResourceIndex;
    public int ViewIndex;
    public RHIResourceState DesiredState;
}
