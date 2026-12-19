using System.Drawing;

namespace Aibou.Rendering;

/// <summary>Provides normalized viewports for common split-screen layouts.</summary>
public static class SplitScreenLayouts
{
    /// <summary>Gets a normalized viewport for the specified layout and index.</summary>
    public static RectangleF GetViewport(SplitScreenLayout layout, int index)
    {
        int count = GetViewCount(layout);
        if ((uint)index >= (uint)count)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, $"Layout {layout} has {count} view(s).");
        }

        return layout switch
        {
            SplitScreenLayout.Single => new RectangleF(0f, 0f, 1f, 1f),
            SplitScreenLayout.TwoHorizontal => new RectangleF(index * 0.5f, 0f, 0.5f, 1f),
            SplitScreenLayout.TwoVertical => new RectangleF(0f, index * 0.5f, 1f, 0.5f),
            SplitScreenLayout.ThreeTopWide => index switch
            {
                0 => new RectangleF(0f, 0f, 1f, 0.5f),
                1 => new RectangleF(0f, 0.5f, 0.5f, 0.5f),
                _ => new RectangleF(0.5f, 0.5f, 0.5f, 0.5f)
            },
            SplitScreenLayout.Four => new RectangleF((index % 2) * 0.5f, (index / 2) * 0.5f, 0.5f, 0.5f),
            _ => throw new ArgumentOutOfRangeException(nameof(layout), layout, "Unknown split-screen layout.")
        };
    }

    /// <summary>Gets the number of views in a layout.</summary>
    public static int GetViewCount(SplitScreenLayout layout) => layout switch
    {
        SplitScreenLayout.Single => 1,
        SplitScreenLayout.TwoHorizontal or SplitScreenLayout.TwoVertical => 2,
        SplitScreenLayout.ThreeTopWide => 3,
        SplitScreenLayout.Four => 4,
        _ => throw new ArgumentOutOfRangeException(nameof(layout), layout, "Unknown split-screen layout.")
    };

    /// <summary>Chooses a standard layout for a player count.</summary>
    public static SplitScreenLayout ForPlayerCount(int count, bool preferVertical = false) => count switch
    {
        1 => SplitScreenLayout.Single,
        2 => preferVertical ? SplitScreenLayout.TwoVertical : SplitScreenLayout.TwoHorizontal,
        3 => SplitScreenLayout.ThreeTopWide,
        4 => SplitScreenLayout.Four,
        _ => throw new ArgumentOutOfRangeException(nameof(count), count, "Player count must be between 1 and 4.")
    };
}
