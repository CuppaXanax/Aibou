namespace Aibou.Rendering.RenderGraph;

/// <summary>Describes the work performed by a render graph frame.</summary>
public readonly struct RenderGraphCost
{
    /// <summary>Creates a frame cost summary.</summary>
    public RenderGraphCost(int passes, int resources, int usages, int copies, int barriers)
    {
        Passes = passes;
        Resources = resources;
        Usages = usages;
        Copies = copies;
        Barriers = barriers;
    }

    /// <summary>Gets the number of pass executions, counting each screen view separately.</summary>
    public int Passes { get; }
    /// <summary>Gets the resource count.</summary>
    public int Resources { get; }
    /// <summary>Gets the usage count.</summary>
    public int Usages { get; }
    /// <summary>Gets the copy count.</summary>
    public int Copies { get; }
    /// <summary>Gets the barrier count.</summary>
    public int Barriers { get; }
    /// <summary>Gets whether the graph is bare.</summary>
    public bool IsBare => Passes == 0;
}
