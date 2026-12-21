using R3;

namespace Aibou.UI;

/// <summary>
/// Retained text element with reactive <see cref="Observable{T}"/> text binding support.
/// </summary>
public class UiText : UiElement
{
    private string _text = string.Empty;
    private UiColor _textColor = UiColor.White;
    private int _fontScale = 1;

    /// <summary>
    /// Initializes a new <see cref="UiText"/> with <see cref="UiAccessibleRole.Text"/>.
    /// </summary>
    public UiText()
    {
        AccessibleRole = UiAccessibleRole.Text;
    }

    /// <summary>
    /// Initializes a new <see cref="UiText"/> with initial text content.
    /// </summary>
    /// <param name="text">The initial display text.</param>
    public UiText(string text)
        : this()
    {
        _text = text ?? string.Empty;
    }

    /// <summary>Gets or sets the displayed text string.</summary>
    public virtual string Text
    {
        get => _text;
        set
        {
            string normalized = value ?? string.Empty;
            if (!string.Equals(_text, normalized, StringComparison.Ordinal))
            {
                _text = normalized;
                MarkLayoutDirty();
                MarkSemanticsDirty();
            }
        }
    }

    /// <summary>Gets or sets the foreground text color.</summary>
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

    /// <summary>
    /// Subscribes this element's <see cref="Text"/> property to an R3 <see cref="Observable{T}"/> stream.
    /// </summary>
    /// <param name="source">The observable string stream.</param>
    /// <returns>A disposable subscription handle.</returns>
    public IDisposable BindText(Observable<string> source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source.Subscribe(this, static (value, self) => self.Text = value ?? string.Empty);
    }
}
