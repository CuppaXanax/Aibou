namespace Aibou.UI;

/// <summary>
/// Base retained UI node supporting flexbox layout properties, accessibility metadata, focusability, and dirty tracking.
/// </summary>
public class UiElement
{
    private readonly List<UiElement> _children = [];
    private float _width;
    private float _height;
    private UiThickness _margin;
    private UiThickness _padding;
    private UiFlexDirection _flexDirection = UiFlexDirection.Column;
    private float _gap;
    private bool _visible = true;

    /// <summary>Gets or sets an optional application-defined element identifier.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets an optional diagnostic name for this element.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the explicit width in pixels, or zero/negative to use automatic sizing.</summary>
    public float Width
    {
        get => _width;
        set
        {
            if (_width != value)
            {
                _width = value;
                MarkLayoutDirty();
            }
        }
    }

    /// <summary>Gets or sets the explicit height in pixels, or zero/negative to use automatic sizing.</summary>
    public float Height
    {
        get => _height;
        set
        {
            if (_height != value)
            {
                _height = value;
                MarkLayoutDirty();
            }
        }
    }

    /// <summary>Gets or sets the outer margin in pixels.</summary>
    public UiThickness Margin
    {
        get => _margin;
        set
        {
            if (_margin != value)
            {
                _margin = value;
                MarkLayoutDirty();
            }
        }
    }

    /// <summary>Gets or sets the inner padding in pixels.</summary>
    public UiThickness Padding
    {
        get => _padding;
        set
        {
            if (_padding != value)
            {
                _padding = value;
                MarkLayoutDirty();
            }
        }
    }

    /// <summary>Gets or sets the primary axis along which child elements are laid out.</summary>
    public UiFlexDirection FlexDirection
    {
        get => _flexDirection;
        set
        {
            if (_flexDirection != value)
            {
                _flexDirection = value;
                MarkLayoutDirty();
            }
        }
    }

    /// <summary>Gets or sets the spacing in pixels inserted between adjacent visible children.</summary>
    public float Gap
    {
        get => _gap;
        set
        {
            if (_gap != value)
            {
                _gap = value;
                MarkLayoutDirty();
            }
        }
    }

    /// <summary>Gets or sets a value indicating whether this element participates in layout, hit-testing, focus, and rendering.</summary>
    public bool Visible
    {
        get => _visible;
        set
        {
            if (_visible != value)
            {
                _visible = value;
                MarkLayoutDirty();
            }
        }
    }

    /// <summary>Gets or sets a value indicating whether this element can receive keyboard or gamepad focus.</summary>
    public bool Focusable { get; set; }

    /// <summary>Gets or sets the semantic accessibility role of this element.</summary>
    public UiAccessibleRole AccessibleRole { get; set; } = UiAccessibleRole.None;

    /// <summary>Gets or sets the human-readable accessibility label announced for this element.</summary>
    public string AccessibleLabel { get; set; } = string.Empty;

    /// <summary>Gets the resolved layout rectangle computed by <see cref="UiLayoutEngine"/>.</summary>
    public UiRect LayoutRect { get; internal set; }

    /// <summary>Gets the parent element in the retained tree, or <see langword="null"/> if this is a root element.</summary>
    public UiElement? Parent { get; private set; }

    /// <summary>Gets the ordered child elements of this node.</summary>
    public IReadOnlyList<UiElement> Children => _children;

    /// <summary>Gets a value indicating whether this element or a descendant requires layout recalculation.</summary>
    public bool IsLayoutDirty { get; private set; } = true;

    /// <summary>Gets a value indicating whether this element or a descendant requires re-rendering.</summary>
    public bool IsVisualDirty { get; private set; } = true;

    internal List<UiElement> InternalChildren => _children;

    /// <summary>
    /// Appends a child element to this node and marks the tree dirty.
    /// </summary>
    /// <param name="child">The child element to add.</param>
    public void AddChild(UiElement child)
    {
        ArgumentNullException.ThrowIfNull(child);
        if (child.Parent is not null)
        {
            throw new InvalidOperationException("Element already belongs to a parent container.");
        }

        child.Parent = this;
        _children.Add(child);
        MarkLayoutDirty();
    }

    /// <summary>
    /// Removes a child element from this node and marks the tree dirty.
    /// </summary>
    /// <param name="child">The child element to remove.</param>
    /// <returns><see langword="true"/> if the child was removed; otherwise <see langword="false"/>.</returns>
    public bool RemoveChild(UiElement child)
    {
        ArgumentNullException.ThrowIfNull(child);
        if (!_children.Remove(child))
        {
            return false;
        }

        child.Parent = null;
        MarkLayoutDirty();
        return true;
    }

    /// <summary>
    /// Removes all child elements from this node and marks the tree dirty.
    /// </summary>
    public void ClearChildren()
    {
        if (_children.Count == 0)
        {
            return;
        }

        for (int i = 0; i < _children.Count; i++)
        {
            _children[i].Parent = null;
        }

        _children.Clear();
        MarkLayoutDirty();
    }

    /// <summary>
    /// Marks this element and all ancestors as needing both layout recalculation and re-rendering.
    /// </summary>
    public void MarkLayoutDirty()
    {
        UiElement? current = this;
        while (current is not null)
        {
            current.IsLayoutDirty = true;
            current.IsVisualDirty = true;
            current = current.Parent;
        }
    }

    /// <summary>
    /// Marks this element and all ancestors as needing re-rendering without invalidating layout geometry.
    /// </summary>
    public void MarkVisualDirty()
    {
        UiElement? current = this;
        while (current is not null)
        {
            current.IsVisualDirty = true;
            current = current.Parent;
        }
    }

    internal void ClearLayoutDirty() => IsLayoutDirty = false;

    internal void ClearVisualDirty() => IsVisualDirty = false;
}
