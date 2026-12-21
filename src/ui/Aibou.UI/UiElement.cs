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
    private FlowDirection _flowDirection;
    private float _gap;
    private bool _visible = true;
    private bool _enabled = true;
    private bool _focusable;
    private bool _isFocused;
    private string _id = string.Empty;
    private string _name = string.Empty;
    private string _accessibleLabel = string.Empty;
    private string _accessibleValue = string.Empty;
    private UiAccessibleRole _accessibleRole;
    private UiAccessibilityState _accessibleStates;
    private UiAccessibilityAction _accessibleActions;
    private int _headingLevel;
    private UiLivePoliteness _livePoliteness;
    private UiColor _focusRingColor = UiColor.Yellow;
    private float _focusRingWidth = 2f;
    private float _platformTextScaleFactor = 1f;
    private readonly Guid _semanticIdentity = Guid.NewGuid();

    /// <summary>Gets or sets an optional application-defined element identifier.</summary>
    public string Id
    {
        get => _id;
        set
        {
            string normalized = value ?? string.Empty;
            if (!string.Equals(_id, normalized, StringComparison.Ordinal))
            {
                _id = normalized;
                MarkSemanticsDirty();
            }
        }
    }

    /// <summary>Gets or sets an optional diagnostic name for this element.</summary>
    public string Name
    {
        get => _name;
        set
        {
            string normalized = value ?? string.Empty;
            if (!string.Equals(_name, normalized, StringComparison.Ordinal))
            {
                _name = normalized;
                MarkSemanticsDirty();
            }
        }
    }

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

    /// <summary>Gets or sets the horizontal flow direction, or <see cref="Aibou.UI.FlowDirection.Inherit"/> to use the parent's direction.</summary>
    public FlowDirection FlowDirection
    {
        get => _flowDirection;
        set
        {
            if (_flowDirection != value)
            {
                _flowDirection = value;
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
                MarkSemanticsDirty();
            }
        }
    }

    /// <summary>Gets or sets whether this element can be interacted with or receive focus.</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled != value)
            {
                _enabled = value;
                MarkVisualDirty();
                MarkSemanticsDirty();
            }
        }
    }

    /// <summary>Gets or sets a value indicating whether this element can receive keyboard or gamepad focus.</summary>
    public bool Focusable
    {
        get => _focusable;
        set
        {
            if (_focusable != value)
            {
                _focusable = value;
                MarkSemanticsDirty();
            }
        }
    }

    /// <summary>Gets or sets the semantic accessibility role of this element.</summary>
    public UiAccessibleRole AccessibleRole
    {
        get => _accessibleRole;
        set
        {
            if (_accessibleRole != value)
            {
                _accessibleRole = value;
                MarkSemanticsDirty();
            }
        }
    }

    /// <summary>Gets or sets the heading level from 1 through 6, or zero when no level is specified.</summary>
    public int HeadingLevel
    {
        get => _headingLevel;
        set
        {
            if (value is < 0 or > 6)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "Heading level must be zero or between one and six.");
            }

            if (_headingLevel != value)
            {
                _headingLevel = value;
                MarkSemanticsDirty();
            }
        }
    }

    /// <summary>Gets or sets the announcement politeness for a live region.</summary>
    public UiLivePoliteness LivePoliteness
    {
        get => _livePoliteness;
        set
        {
            if (_livePoliteness != value)
            {
                _livePoliteness = value;
                MarkSemanticsDirty();
            }
        }
    }

    /// <summary>Gets or sets the human-readable accessibility label announced for this element.</summary>
    public string AccessibleLabel
    {
        get => _accessibleLabel;
        set
        {
            string normalized = value ?? string.Empty;
            if (!string.Equals(_accessibleLabel, normalized, StringComparison.Ordinal))
            {
                _accessibleLabel = normalized;
                MarkSemanticsDirty();
            }
        }
    }

    /// <summary>Gets or sets the current accessibility value exposed to assistive technology.</summary>
    public string AccessibleValue
    {
        get => _accessibleValue;
        set
        {
            string normalized = value ?? string.Empty;
            if (!string.Equals(_accessibleValue, normalized, StringComparison.Ordinal))
            {
                _accessibleValue = normalized;
                MarkSemanticsDirty();
            }
        }
    }

    /// <summary>Gets or sets additional accessibility states such as checked, expanded, or selected.</summary>
    public UiAccessibilityState AccessibleStates
    {
        get => _accessibleStates;
        set
        {
            if (_accessibleStates != value)
            {
                _accessibleStates = value;
                MarkSemanticsDirty();
            }
        }
    }

    /// <summary>Gets or sets the accessibility actions supported by this element.</summary>
    public UiAccessibilityAction AccessibleActions
    {
        get => _accessibleActions;
        set
        {
            if (_accessibleActions != value)
            {
                _accessibleActions = value;
                MarkSemanticsDirty();
            }
        }
    }

    /// <summary>Gets or sets the color used to draw this element's keyboard focus ring.</summary>
    public UiColor FocusRingColor
    {
        get => _focusRingColor;
        set
        {
            if (_focusRingColor != value)
            {
                _focusRingColor = value;
                MarkVisualDirty();
            }
        }
    }

    /// <summary>Gets or sets the keyboard focus ring thickness in pixels; zero disables the ring.</summary>
    public float FocusRingWidth
    {
        get => _focusRingWidth;
        set
        {
            float normalized = MathF.Max(0f, value);
            if (_focusRingWidth != normalized)
            {
                _focusRingWidth = normalized;
                MarkVisualDirty();
            }
        }
    }

    /// <summary>Gets a value indicating whether this element currently holds keyboard or gamepad focus.</summary>
    public bool IsFocused
    {
        get => _isFocused;
        internal set
        {
            if (_isFocused != value)
            {
                _isFocused = value;
                MarkVisualDirty();
                MarkSemanticsDirty();
            }
        }
    }

    /// <summary>Gets the stable process-wide identity of this element, independent of <see cref="Id"/>.</summary>
    public Guid SemanticIdentity => _semanticIdentity;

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

    /// <summary>Gets a value indicating whether this element or a descendant requires its semantics to be rebuilt.</summary>
    public bool IsSemanticsDirty { get; private set; } = true;

    internal List<UiElement> InternalChildren => _children;

    internal float PlatformTextScaleFactor => _platformTextScaleFactor;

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
        child.SetPlatformTextScaleFactor(PlatformTextScaleFactor);
        _children.Add(child);
        MarkLayoutDirty();
        MarkSemanticsDirty();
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
        MarkSemanticsDirty();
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
        MarkSemanticsDirty();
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

    /// <summary>Marks this element and its ancestors as needing an accessibility semantics update.</summary>
    public void MarkSemanticsDirty()
    {
        UiElement? current = this;
        while (current is not null)
        {
            current.IsSemanticsDirty = true;
            current = current.Parent;
        }
    }

    internal void ClearLayoutDirty() => IsLayoutDirty = false;

    internal void ClearVisualDirty() => IsVisualDirty = false;

    internal void ClearSemanticsDirty() => IsSemanticsDirty = false;

    internal void SetPlatformTextScaleFactor(float scale)
    {
        if (_platformTextScaleFactor != scale)
        {
            _platformTextScaleFactor = scale;
            OnPlatformTextScaleFactorChanged();
        }

        for (int i = 0; i < _children.Count; i++)
        {
            _children[i].SetPlatformTextScaleFactor(scale);
        }
    }

    private protected virtual void OnPlatformTextScaleFactorChanged() => MarkLayoutDirty();
}
