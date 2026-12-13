using System.Numerics;

namespace Aibou.Surfaces;

/// <summary>
/// Places an <see cref="ISurface"/> into either 2D screen space or 3D world space for compositing and hit-testing.
/// </summary>
public sealed class SurfaceLayer
{
    /// <summary>
    /// Initializes a new 2D screen-space <see cref="SurfaceLayer"/>.
    /// </summary>
    /// <param name="surface">The backing surface.</param>
    /// <param name="positionPx">Top-left screen position in pixels.</param>
    /// <param name="sizePx">Display width and height in pixels.</param>
    /// <param name="zOrder">Compositing and hit-test priority; higher values appear in front.</param>
    /// <param name="opacity">Opacity multiplier in the range [0, 1].</param>
    /// <param name="interactive">Whether this layer participates in pointer hit-testing.</param>
    /// <param name="visible">Whether this layer is visible and eligible for compositing and hit-testing.</param>
    public SurfaceLayer(
        ISurface surface,
        Vector2 positionPx,
        Vector2 sizePx,
        int zOrder = 0,
        float opacity = 1f,
        bool interactive = true,
        bool visible = true)
    {
        ArgumentNullException.ThrowIfNull(surface);

        Surface = surface;
        Space = SurfaceSpace.Screen2D;
        PositionPx = positionPx;
        SizePx = sizePx;
        ZOrder = zOrder;
        Opacity = opacity;
        Interactive = interactive;
        Visible = visible;
    }

    /// <summary>
    /// Initializes a new 3D world-space <see cref="SurfaceLayer"/>.
    /// </summary>
    /// <param name="surface">The backing surface.</param>
    /// <param name="transform">World-space quad transform and physical size in meters.</param>
    /// <param name="zOrder">Sort hint for layer ordering.</param>
    /// <param name="opacity">Opacity multiplier in the range [0, 1].</param>
    /// <param name="interactive">Whether this layer participates in 3D ray hit-testing.</param>
    /// <param name="visible">Whether this layer is visible and eligible for compositing and hit-testing.</param>
    public SurfaceLayer(
        ISurface surface,
        SurfaceTransform3D transform,
        int zOrder = 0,
        float opacity = 1f,
        bool interactive = true,
        bool visible = true)
    {
        ArgumentNullException.ThrowIfNull(surface);

        Surface = surface;
        Space = SurfaceSpace.World3D;
        Transform = transform;
        ZOrder = zOrder;
        Opacity = opacity;
        Interactive = interactive;
        Visible = visible;
    }

    /// <summary>Gets the backing surface rendered by this layer.</summary>
    public ISurface Surface { get; }

    /// <summary>Gets the coordinate space of this layer.</summary>
    public SurfaceSpace Space { get; }

    /// <summary>Gets or sets the top-left screen-space position in pixels (used when <see cref="Space"/> is <see cref="SurfaceSpace.Screen2D"/>).</summary>
    public Vector2 PositionPx { get; set; }

    /// <summary>Gets or sets the screen-space width and height in pixels (used when <see cref="Space"/> is <see cref="SurfaceSpace.Screen2D"/>).</summary>
    public Vector2 SizePx { get; set; }

    /// <summary>Gets or sets the world-space transform (used when <see cref="Space"/> is <see cref="SurfaceSpace.World3D"/>).</summary>
    public SurfaceTransform3D Transform { get; set; }

    /// <summary>Gets or sets the layer Z-order; higher values are composited on top and hit-tested first in 2D.</summary>
    public int ZOrder { get; set; }

    /// <summary>Gets or sets the layer opacity multiplier.</summary>
    public float Opacity { get; set; }

    /// <summary>Gets or sets a value indicating whether this layer accepts pointer hit-testing.</summary>
    public bool Interactive { get; set; }

    /// <summary>Gets or sets a value indicating whether this layer is visible.</summary>
    public bool Visible { get; set; }

    /// <summary>
    /// Creates a 2D screen-space <see cref="SurfaceLayer"/>.
    /// </summary>
    /// <param name="surface">The backing surface.</param>
    /// <param name="positionPx">Top-left screen position in pixels.</param>
    /// <param name="sizePx">Display width and height in pixels.</param>
    /// <param name="zOrder">Compositing and hit-test priority; higher values appear in front.</param>
    /// <param name="opacity">Opacity multiplier.</param>
    /// <param name="interactive">Whether this layer participates in pointer hit-testing.</param>
    /// <param name="visible">Whether this layer is visible.</param>
    /// <returns>A new screen-space <see cref="SurfaceLayer"/>.</returns>
    public static SurfaceLayer CreateScreen2D(
        ISurface surface,
        Vector2 positionPx,
        Vector2 sizePx,
        int zOrder = 0,
        float opacity = 1f,
        bool interactive = true,
        bool visible = true) =>
        new(surface, positionPx, sizePx, zOrder, opacity, interactive, visible);

    /// <summary>
    /// Creates a 3D world-space <see cref="SurfaceLayer"/>.
    /// </summary>
    /// <param name="surface">The backing surface.</param>
    /// <param name="transform">World-space quad transform and physical size in meters.</param>
    /// <param name="zOrder">Sort hint for layer ordering.</param>
    /// <param name="opacity">Opacity multiplier.</param>
    /// <param name="interactive">Whether this layer participates in 3D ray hit-testing.</param>
    /// <param name="visible">Whether this layer is visible.</param>
    /// <returns>A new world-space <see cref="SurfaceLayer"/>.</returns>
    public static SurfaceLayer CreateWorld3D(
        ISurface surface,
        SurfaceTransform3D transform,
        int zOrder = 0,
        float opacity = 1f,
        bool interactive = true,
        bool visible = true) =>
        new(surface, transform, zOrder, opacity, interactive, visible);
}
