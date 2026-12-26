namespace Aibou.Vfx;

/// <summary>Selects boundary handling along the edges of the visual fluid grid.</summary>
public enum VfxFluidBoundary
{
    /// <summary>Solid no-penetration walls on all sides (reflective for ripples).</summary>
    Closed = 0,
    /// <summary>Solid floor and side walls with open top outflow for rising smoke and fire plumes.</summary>
    OpenTop = 1,
    /// <summary>Open outflow/absorbing boundaries on all sides.</summary>
    Open = 2
}
