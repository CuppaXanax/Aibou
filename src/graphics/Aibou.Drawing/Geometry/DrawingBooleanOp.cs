namespace Aibou.Drawing;

/// <summary>Area operation between two paths.</summary>
public enum DrawingBooleanOp
{
    /// <summary>Returns the area covered by either path.</summary>
    Union,
    /// <summary>Returns the area covered by both paths.</summary>
    Intersection,
    /// <summary>Returns the first path excluding the second.</summary>
    Difference,
    /// <summary>Returns the area covered by exactly one path.</summary>
    ExclusiveOr
}
