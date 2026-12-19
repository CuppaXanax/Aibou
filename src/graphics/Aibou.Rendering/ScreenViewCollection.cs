using System.Collections;
using System.Drawing;
using System.Numerics;

namespace Aibou.Rendering;

/// <summary>Owns the ordered screen views rendered by a renderer.</summary>
public sealed class ScreenViewCollection : IReadOnlyList<ScreenView>
{
    /// <summary>The maximum number of screen views.</summary>
    public const int MaxViews = 4;

    private readonly List<ScreenView> _views = new(MaxViews);

    /// <summary>Gets the number of registered views.</summary>
    public int Count => _views.Count;

    /// <summary>Gets the view at the specified index.</summary>
    public ScreenView this[int index] => _views[index];

    /// <summary>Creates an empty screen-view collection.</summary>
    public ScreenViewCollection()
    {
    }

    /// <summary>Adds a camera and normalized back-buffer rectangle.</summary>
    public ScreenView Add(CameraState camera, RectangleF viewport)
    {
        if (_views.Count == MaxViews)
        {
            throw new InvalidOperationException($"A renderer supports at most {MaxViews} screen views.");
        }

        var view = new ScreenView(camera, viewport);
        _views.Add(view);
        return view;
    }

    /// <summary>Removes the specified view.</summary>
    public bool Remove(ScreenView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return _views.Remove(view);
    }

    /// <summary>Removes all screen views.</summary>
    public void Clear() => _views.Clear();

    /// <summary>Applies the selected layout to the first views, leaving any additional views unchanged.</summary>
    public void ApplyLayout(SplitScreenLayout layout)
    {
        int count = SplitScreenLayouts.GetViewCount(layout);
        int applyCount = Math.Min(count, _views.Count);
        for (int i = 0; i < applyCount; i++)
        {
            _views[i].Viewport = SplitScreenLayouts.GetViewport(layout, i);
        }
    }

    /// <summary>Finds the topmost enabled view containing a back-buffer pixel position.</summary>
    public ScreenView? HitTest(Vector2 backBufferPixel, uint backBufferWidth, uint backBufferHeight)
    {
        for (int i = _views.Count - 1; i >= 0; i--)
        {
            ScreenView view = _views[i];
            if (!view.Enabled)
            {
                continue;
            }

            Rectangle rect = view.GetPixelRect(backBufferWidth, backBufferHeight);
            if (backBufferPixel.X >= rect.Left && backBufferPixel.X < rect.Right &&
                backBufferPixel.Y >= rect.Top && backBufferPixel.Y < rect.Bottom)
            {
                return view;
            }
        }

        return null;
    }

    /// <inheritdoc />
    public IEnumerator<ScreenView> GetEnumerator() => _views.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    internal static void ValidateViewport(RectangleF viewport, string parameterName)
    {
        if (!float.IsFinite(viewport.X) || !float.IsFinite(viewport.Y) ||
            !float.IsFinite(viewport.Width) || !float.IsFinite(viewport.Height) ||
            viewport.X < 0f || viewport.Y < 0f ||
            viewport.Width <= 0f || viewport.Height <= 0f ||
            viewport.Right > 1f || viewport.Bottom > 1f)
        {
            throw new ArgumentOutOfRangeException(parameterName, viewport,
                "A screen-view viewport must be finite, non-empty, and fully contained in normalized [0,1] back-buffer coordinates.");
        }
    }
}
