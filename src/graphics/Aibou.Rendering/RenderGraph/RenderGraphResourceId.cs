using Aibou.Rhi;

namespace Aibou.Rendering.RenderGraph;

/// <summary>Represents render graph resource ID.</summary>
public readonly record struct RenderGraphResourceId(int Index)
{
    /// <summary>Gets the invalid.</summary>
    public static RenderGraphResourceId Invalid => new(-1);
    /// <summary>Gets the is valid.</summary>
    public bool IsValid => Index >= 0;
}
