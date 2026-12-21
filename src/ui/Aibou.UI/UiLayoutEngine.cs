namespace Aibou.UI;

/// <summary>
/// Single-pass flexbox row and column layout solver for retained <see cref="UiElement"/> trees with zero steady-state allocations when clean.
/// </summary>
public sealed class UiLayoutEngine
{
    private float _lastViewportWidth = float.NaN;
    private float _lastViewportHeight = float.NaN;

    /// <summary>
    /// Computes <see cref="UiElement.LayoutRect"/> across <paramref name="root"/> when layout is dirty or viewport dimensions changed.
    /// </summary>
    /// <param name="root">The root element of the UI tree.</param>
    /// <param name="viewportWidth">Available viewport width in pixels.</param>
    /// <param name="viewportHeight">Available viewport height in pixels.</param>
    /// <returns><see langword="true"/> if layout was recalculated; <see langword="false"/> if the tree was already clean.</returns>
    public bool Layout(UiElement root, float viewportWidth, float viewportHeight)
    {
        ArgumentNullException.ThrowIfNull(root);

        if (!root.IsLayoutDirty && _lastViewportWidth == viewportWidth && _lastViewportHeight == viewportHeight)
        {
            return false;
        }

        _lastViewportWidth = viewportWidth;
        _lastViewportHeight = viewportHeight;

        if (!root.Visible)
        {
            root.LayoutRect = UiRect.Empty;
            root.ClearLayoutDirty();
            return true;
        }

        float rootWidth = root.Width > 0f
            ? root.Width
            : MathF.Max(0f, viewportWidth - root.Margin.Horizontal);
        float rootHeight = root.Height > 0f
            ? root.Height
            : MathF.Max(0f, viewportHeight - root.Margin.Vertical);

        UiRect rootRect = new(root.Margin.Left, root.Margin.Top, rootWidth, rootHeight);
        LayoutNode(root, rootRect, FlowDirection.LeftToRight);
        return true;
    }

    private static void LayoutNode(UiElement node, UiRect assignedRect, FlowDirection inheritedFlowDirection)
    {
        node.LayoutRect = assignedRect;
        FlowDirection flowDirection = node.FlowDirection == FlowDirection.Inherit
            ? inheritedFlowDirection
            : node.FlowDirection;

        float contentX = assignedRect.X + node.Padding.Left;
        float contentY = assignedRect.Y + node.Padding.Top;
        float contentWidth = MathF.Max(0f, assignedRect.Width - node.Padding.Horizontal);
        float contentHeight = MathF.Max(0f, assignedRect.Height - node.Padding.Vertical);

        List<UiElement> children = node.InternalChildren;
        bool isRow = node.FlexDirection == UiFlexDirection.Row;
        float cursor = 0f;
        int visibleCount = 0;

        for (int i = 0; i < children.Count; i++)
        {
            UiElement child = children[i];
            if (!child.Visible)
            {
                child.LayoutRect = UiRect.Empty;
                child.ClearLayoutDirty();
                continue;
            }

            if (visibleCount > 0)
            {
                cursor += node.Gap;
            }

            float childWidth = ResolveChildWidth(child, contentWidth, isRow);
            float childHeight = ResolveChildHeight(child, contentHeight, isRow);

            float childX;
            float childY;
            if (isRow)
            {
                childX = flowDirection == FlowDirection.RightToLeft
                    ? contentX + contentWidth - cursor - child.Margin.Right - childWidth
                    : contentX + cursor + child.Margin.Left;
                childY = contentY + child.Margin.Top;
                cursor += child.Margin.Horizontal + childWidth;
            }
            else
            {
                childX = flowDirection == FlowDirection.RightToLeft
                    ? contentX + contentWidth - child.Margin.Right - childWidth
                    : contentX + child.Margin.Left;
                childY = contentY + cursor + child.Margin.Top;
                cursor += child.Margin.Vertical + childHeight;
            }

            LayoutNode(child, new UiRect(childX, childY, childWidth, childHeight), flowDirection);
            visibleCount++;
        }

        node.ClearLayoutDirty();
    }

    private static float ResolveChildWidth(UiElement child, float parentContentWidth, bool parentIsRow)
    {
        if (child.Width > 0f)
        {
            return child.Width;
        }

        if (!parentIsRow)
        {
            return MathF.Max(0f, parentContentWidth - child.Margin.Horizontal);
        }

        return MeasureIntrinsicWidth(child);
    }

    private static float ResolveChildHeight(UiElement child, float parentContentHeight, bool parentIsRow)
    {
        if (child.Height > 0f)
        {
            return child.Height;
        }

        if (parentIsRow)
        {
            return MathF.Max(0f, parentContentHeight - child.Margin.Vertical);
        }

        return MeasureIntrinsicHeight(child);
    }

    private static float MeasureIntrinsicWidth(UiElement element) => element switch
    {
        UiText text => UiBitmapFont.MeasureWidth(text.Text, text.EffectiveFontScale) + text.Padding.Horizontal,
        UiButton button => UiBitmapFont.MeasureWidth(button.Label, button.EffectiveFontScale) + button.Padding.Horizontal + 12f,
        _ => element.Padding.Horizontal
    };

    private static float MeasureIntrinsicHeight(UiElement element) => element switch
    {
        UiText text => UiBitmapFont.MeasureHeight(text.EffectiveFontScale) + text.Padding.Vertical,
        UiButton button => UiBitmapFont.MeasureHeight(button.EffectiveFontScale) + button.Padding.Vertical + 10f,
        _ => element.Padding.Vertical
    };
}
