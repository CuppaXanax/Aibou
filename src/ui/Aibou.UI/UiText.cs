using Aibou.Drawing;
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
    private float _fontSize = 10f;
    private IDrawingFontFace _fontFace = DefaultFontFace;
    private DrawingFontVariations _variations = DrawingFontVariations.Empty;
    private DrawingGlyphRun? _glyphRun;
    private IDrawingTextShaper? _glyphRunShaper;
    private string? _glyphRunText;
    private IDrawingFontFace? _glyphRunFont;
    private float _glyphRunFontSize;
    private DrawingFontVariations? _glyphRunVariations;
    private bool _glyphRunRightToLeft;
    private bool _glyphRunFailed;

    private static readonly IDrawingFontFace DefaultFontFace = new VectorBuiltinFontFace();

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
                _glyphRun = null;
                RetainedGlyphRun = null;
                _glyphRunFailed = false;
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

    /// <summary>Gets or sets the font face used for retained text geometry.</summary>
    public IDrawingFontFace FontFace
    {
        get => _fontFace;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (!ReferenceEquals(_fontFace, value))
            {
                _fontFace = value;
                _glyphRun = null;
                RetainedGlyphRun = null;
                _glyphRunFailed = false;
                MarkLayoutDirty();
            }
        }
    }

    /// <summary>Gets or sets the OpenType variation coordinates used to shape and render this text.</summary>
    public DrawingFontVariations Variations
    {
        get => _variations;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (!_variations.Equals(value))
            {
                _variations = value;
                _glyphRun = null;
                RetainedGlyphRun = null;
                _glyphRunFailed = false;
                MarkLayoutDirty();
            }
        }
    }

    /// <summary>Gets or sets the point size used for retained text geometry.</summary>
    public float FontSize
    {
        get => _fontSize;
        set
        {
            if (!float.IsFinite(value) || value <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "Font size must be finite and positive.");
            }

            if (_fontSize != value)
            {
                _fontSize = value;
                _glyphRun = null;
                RetainedGlyphRun = null;
                _glyphRunFailed = false;
                MarkLayoutDirty();
            }
        }
    }

    internal float EffectiveFontSize => _fontSize * PlatformTextScaleFactor;

    internal int EffectiveFontScale => Math.Max(1, (int)MathF.Round(_fontScale * PlatformTextScaleFactor));

    private protected override void OnPlatformTextScaleFactorChanged()
    {
        _glyphRun = null;
        RetainedGlyphRun = null;
        _glyphRunFailed = false;
        base.OnPlatformTextScaleFactorChanged();
    }

    internal DrawingGlyphRun? GetGlyphRun(IDrawingTextShaper shaper, bool rightToLeft = false)
    {
        if ((_glyphRun is not null || _glyphRunFailed) &&
            ReferenceEquals(_glyphRunShaper, shaper) &&
            ReferenceEquals(_glyphRunFont, _fontFace) &&
            _glyphRunFontSize == EffectiveFontSize &&
            _glyphRunVariations?.Equals(_variations) == true &&
            _glyphRunRightToLeft == rightToLeft &&
            string.Equals(_glyphRunText, Text, StringComparison.Ordinal))
        {
            return RetainedGlyphRun = _glyphRun;
        }

        _glyphRunShaper = shaper;
        _glyphRunFont = _fontFace;
        _glyphRunFontSize = EffectiveFontSize;
        _glyphRunVariations = _variations;
        _glyphRunText = Text;
        _glyphRunRightToLeft = rightToLeft;
        _glyphRunFailed = false;
        try
        {
            DrawingTextStyle style = new(_fontFace, EffectiveFontSize, DrawingColor.White)
            {
                Direction = rightToLeft ? DrawingTextDirection.RightToLeft : DrawingTextDirection.Auto,
                Variations = _variations
            };
            DrawingGlyphRun shaped = shaper.Shape(Text.AsSpan(), style);
            _glyphRun = rightToLeft && shaper is not IDrawingBidiTextShaper
                ? UiTextGeometry.ToRightToLeft(shaped)
                : shaped;
            return RetainedGlyphRun = _glyphRun;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            _glyphRun = null;
            _glyphRunFailed = true;
            return RetainedGlyphRun = null;
        }
    }

    internal DrawingGlyphRun? RetainedGlyphRun { get; private set; }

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
