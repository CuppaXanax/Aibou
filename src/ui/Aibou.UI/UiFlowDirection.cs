namespace Aibou.UI;

/// <summary>Specifies the horizontal flow direction used when laying out a retained UI tree.</summary>
public enum UiFlowDirection
{
    /// <summary>Inherit the direction from the parent, or use left-to-right at the root.</summary>
    Inherit = 0,

    /// <summary>Lay out row children from left to right.</summary>
    LeftToRight = 1,

    /// <summary>Lay out row children from right to left.</summary>
    RightToLeft = 2
}
