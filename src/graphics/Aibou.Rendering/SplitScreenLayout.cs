using System.Drawing;

namespace Aibou.Rendering;

/// <summary>Common arrangements for local-player screen views.</summary>
public enum SplitScreenLayout : byte
{
    /// <summary>One view fills the back buffer.</summary>
    Single,
    /// <summary>Two views side by side.</summary>
    TwoHorizontal,
    /// <summary>Two views stacked top to bottom.</summary>
    TwoVertical,
    /// <summary>One wide top view and two bottom views.</summary>
    ThreeTopWide,
    /// <summary>Four equal quadrants.</summary>
    Four
}
