using Aibou.Rhi;

namespace Aibou.Rendering.RenderGraph;

public readonly record struct RenderGraphResourceId(int Index)
{
    public static RenderGraphResourceId Invalid => new(-1);
    public bool IsValid => Index >= 0;
}
