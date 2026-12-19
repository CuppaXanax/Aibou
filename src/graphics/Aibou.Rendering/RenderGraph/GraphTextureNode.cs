using Aibou.Rhi;

namespace Aibou.Rendering.RenderGraph;

internal struct GraphTextureNode
{
    public string Name;
    public RhiTextureHandle Handle;
    public RhiTextureDesc Desc;
    public RhiResourceState CurrentState;
    public bool IsExternal;
    public int ViewIndex;
    public RenderGraphTextureKey? HistoryKey;
    public int HistorySlot;
}
