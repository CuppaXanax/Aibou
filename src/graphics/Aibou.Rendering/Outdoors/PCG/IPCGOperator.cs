namespace Aibou.Rendering.Outdoors.PCG;

/// <summary>A reusable point-buffer processing stage in a PCG graph.</summary>
public interface IPCGOperator
{
    /// <summary>Processes points in place for the current tile.</summary>
    void Execute(PCGPointBuffer points, in PCGTileContext context);
}
