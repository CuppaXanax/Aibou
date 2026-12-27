using Aibou.RHI;

namespace Aibou.Rendering.RenderGraph;

/// <summary>Identifies a logical texture resource within one render graph; it is not a GPU texture handle.</summary>
public readonly record struct RenderGraphResourceId(int Index)
{
    /// <summary>Gets the sentinel value that does not identify a resource.</summary>
    public static RenderGraphResourceId Invalid => new(-1);
    /// <summary>Returns <see langword="true"/> when <see cref="Index"/> is non-negative; it does not check whether the index belongs to the current graph frame.</summary>
    public bool IsValid => Index >= 0;
}
