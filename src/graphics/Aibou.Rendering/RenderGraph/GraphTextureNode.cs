using Aibou.RHI;

namespace Aibou.Rendering.RenderGraph;

internal struct GraphTextureNode
{
    public string Name;
    public RHITextureHandle Handle;
    public RHITextureDesc Desc;
    public RHIResourceState CurrentState;
    public bool IsExternal;
    public int ViewIndex;
    public RenderGraphTextureKey? HistoryKey;
    public int HistorySlot;
}
