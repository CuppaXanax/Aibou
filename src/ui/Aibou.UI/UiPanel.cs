namespace Aibou.UI;

/// <summary>
/// Retained container element that renders a filled background and optional border.
/// </summary>
public class UiPanel : UiElement
{
    private UiColor _backgroundColor = UiColor.Transparent;
    private UiColor _borderColor = UiColor.Transparent;
    private float _borderWidth;

    /// <summary>
    /// Initializes a new <see cref="UiPanel"/> with <see cref="UiAccessibleRole.Panel"/>.
    /// </summary>
    public UiPanel()
    {
        AccessibleRole = UiAccessibleRole.Panel;
    }

    /// <summary>Gets or sets the background fill color.</summary>
    public UiColor BackgroundColor
    {
        get => _backgroundColor;
        set
        {
            if (_backgroundColor != value)
            {
                _backgroundColor = value;
                MarkVisualDirty();
            }
        }
    }

    /// <summary>Gets or sets the border stroke color.</summary>
    public UiColor BorderColor
    {
        get => _borderColor;
        set
        {
            if (_borderColor != value)
            {
                _borderColor = value;
                MarkVisualDirty();
            }
        }
    }

    /// <summary>Gets or sets the border thickness in pixels.</summary>
    public float BorderWidth
    {
        get => _borderWidth;
        set
        {
            if (_borderWidth != value)
            {
                _borderWidth = value;
                MarkVisualDirty();
            }
        }
    }
}
