namespace Aibou.Drawing;

/// <summary>Appearance of joins between stroke segments.</summary>
public enum DrawingLineJoin
{
    /// <summary>Extend edges to their intersection.</summary>
    Miter,
    /// <summary>Cut off the corner.</summary>
    Bevel,
    /// <summary>Round the corner.</summary>
    Round
}
