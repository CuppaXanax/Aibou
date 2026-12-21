using R3;

namespace Aibou.UI;

/// <summary>
/// Interactive retained button element with hover, pressed, and focused visual states and an R3 <see cref="Clicked"/> stream.
/// </summary>
public sealed class UiButton : UiElement, IDisposable
{
    private readonly Subject<Unit> _clicked = new();
    private string _label = string.Empty;
    private UiColor _backgroundColor = new(56, 62, 78, 255);
    private UiColor _hoverColor = new(74, 84, 108, 255);
    private UiColor _pressedColor = new(42, 98, 210, 255);
    private UiColor _focusedColor = new(64, 106, 196, 255);
    private UiColor _textColor = UiColor.White;
    private int _fontScale = 1;
    private float _platformTextScaleFactor = 1f;
    private bool _isHovered;
    private bool _isPressed;

    /// <summary>
    /// Initializes a new <see cref="UiButton"/> with focusability enabled and <see cref="UiAccessibleRole.Button"/>.
    /// </summary>
    public UiButton()
    {
        Focusable = true;
        AccessibleRole = UiAccessibleRole.Button;
        AccessibleActions = UiAccessibilityAction.Invoke | UiAccessibilityAction.Focus;
    }

    /// <summary>
    /// Initializes a new <see cref="UiButton"/> with the specified label.
    /// </summary>
    /// <param name="label">The button label text.</param>
    public UiButton(string label)
        : this()
    {
        _label = label ?? string.Empty;
        AccessibleLabel = _label;
    }

    /// <summary>Gets or sets the button label text.</summary>
    public string Label
    {
        get => _label;
        set
        {
            string normalized = value ?? string.Empty;
            if (!string.Equals(_label, normalized, StringComparison.Ordinal))
            {
                _label = normalized;
                MarkLayoutDirty();
                MarkSemanticsDirty();
            }
        }
    }

    /// <summary>Gets or sets the default resting background color.</summary>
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

    /// <summary>Gets or sets the background color while hovered by a pointer.</summary>
    public UiColor HoverColor
    {
        get => _hoverColor;
        set
        {
            if (_hoverColor != value)
            {
                _hoverColor = value;
                MarkVisualDirty();
            }
        }
    }

    /// <summary>Gets or sets the background color while pressed.</summary>
    public UiColor PressedColor
    {
        get => _pressedColor;
        set
        {
            if (_pressedColor != value)
            {
                _pressedColor = value;
                MarkVisualDirty();
            }
        }
    }

    /// <summary>Gets or sets the background color while focused.</summary>
    public UiColor FocusedColor
    {
        get => _focusedColor;
        set
        {
            if (_focusedColor != value)
            {
                _focusedColor = value;
                MarkVisualDirty();
            }
        }
    }

    /// <summary>Gets or sets the label text color.</summary>
    public UiColor TextColor
    {
        get => _textColor;
        set
        {
            if (_textColor != value)
            {
                _textColor = value;
                MarkVisualDirty();
            }
        }
    }

    /// <summary>Gets or sets the integer bitmap font scale multiplier (minimum 1).</summary>
    public int FontScale
    {
        get => _fontScale;
        set
        {
            int clamped = Math.Max(1, value);
            if (_fontScale != clamped)
            {
                _fontScale = clamped;
                MarkLayoutDirty();
            }
        }
    }

    internal int EffectiveFontScale => Math.Max(1, (int)MathF.Round(_fontScale * _platformTextScaleFactor));

    internal float PlatformTextScaleFactor
    {
        get => _platformTextScaleFactor;
        set
        {
            if (_platformTextScaleFactor != value)
            {
                _platformTextScaleFactor = value;
                MarkLayoutDirty();
            }
        }
    }

    /// <summary>Gets a value indicating whether the pointer is currently hovering over this button.</summary>
    public bool IsHovered
    {
        get => _isHovered;
        internal set
        {
            if (_isHovered != value)
            {
                _isHovered = value;
                MarkVisualDirty();
                MarkSemanticsDirty();
            }
        }
    }

    /// <summary>Gets a value indicating whether this button is currently pressed.</summary>
    public bool IsPressed
    {
        get => _isPressed;
        internal set
        {
            if (_isPressed != value)
            {
                _isPressed = value;
                MarkVisualDirty();
                MarkSemanticsDirty();
            }
        }
    }

    /// <summary>Gets a value indicating whether this button currently holds keyboard or gamepad focus.</summary>
    public new bool IsFocused => base.IsFocused;

    /// <summary>Gets the reactive stream emitted whenever this button is activated.</summary>
    public Observable<Unit> Clicked => _clicked;

    /// <summary>
    /// Programmatically activates this button and emits on <see cref="Clicked"/>.
    /// </summary>
    public void Click()
    {
        if (Visible && Enabled)
        {
            _clicked.OnNext(Unit.Default);
        }
    }

    /// <summary>
    /// Disposes the underlying reactive click subject.
    /// </summary>
    public void Dispose() => _clicked.Dispose();
}
