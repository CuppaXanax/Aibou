using System.Drawing;
using System.Numerics;

namespace Aibou.Rendering;

/// <summary>Describes a camera rendered into a normalized rectangle of the back buffer.</summary>
public sealed class ScreenView
{
    private RectangleF _viewport;

    /// <summary>Gets or sets the camera copied for this view.</summary>
    public CameraState Camera { get; set; }

    /// <summary>Gets or sets the normalized top-left-origin back-buffer rectangle.</summary>
    public RectangleF Viewport
    {
        get => _viewport;
        set
        {
            ScreenViewCollection.ValidateViewport(value, nameof(Viewport));
            _viewport = value;
        }
    }

    /// <summary>Gets or sets the object visibility mask combined with each object's mask.</summary>
    public uint CullMask { get; set; } = uint.MaxValue;

    /// <summary>Gets or sets whether this view is rendered.</summary>
    public bool Enabled { get; set; } = true;

    internal ScreenView(CameraState camera, RectangleF viewport)
    {
        Camera = camera;
        Viewport = viewport;
    }

    /// <summary>Converts a back-buffer pixel position to normalized coordinates within this view.</summary>
    public Vector2 ToViewNormalized(Vector2 backBufferPixel, uint backBufferWidth, uint backBufferHeight)
    {
        if (backBufferWidth == 0 || backBufferHeight == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(backBufferWidth), "Back-buffer dimensions must be non-zero.");
        }

        Rectangle pixelRect = GetPixelRect(backBufferWidth, backBufferHeight);
        if (pixelRect.Width == 0 || pixelRect.Height == 0)
        {
            throw new InvalidOperationException("The view has an empty pixel rectangle at the supplied back-buffer size.");
        }

        return new Vector2(
            (backBufferPixel.X - pixelRect.Left) / pixelRect.Width,
            (backBufferPixel.Y - pixelRect.Top) / pixelRect.Height);
    }

    /// <summary>Gets this view's integer back-buffer rectangle by flooring each normalized edge.</summary>
    public Rectangle GetPixelRect(uint backBufferWidth, uint backBufferHeight)
    {
        int left = checked((int)Math.Floor((double)_viewport.Left * backBufferWidth));
        int top = checked((int)Math.Floor((double)_viewport.Top * backBufferHeight));
        int right = checked((int)Math.Floor((double)_viewport.Right * backBufferWidth));
        int bottom = checked((int)Math.Floor((double)_viewport.Bottom * backBufferHeight));
        return Rectangle.FromLTRB(left, top, right, bottom);
    }
}
