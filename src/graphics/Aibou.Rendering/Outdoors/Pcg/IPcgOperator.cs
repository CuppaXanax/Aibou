namespace Aibou.Rendering.Outdoors.Pcg;

/// <summary>A reusable point-buffer processing stage in a PCG graph.</summary>
public interface IPcgOperator
{
    /// <summary>Processes points in place for the current tile.</summary>
    void Execute(PcgPointBuffer points, in PcgTileContext context);
}
