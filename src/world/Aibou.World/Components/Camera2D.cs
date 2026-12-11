using System.Numerics;

namespace Aibou.World.Components;

/// <summary>
/// Unmanaged 2D orthographic camera component that maps Y-up 2D world coordinates to Y-down screen pixel coordinates.
/// </summary>
public struct Camera2D
{
    /// <summary>
    /// Per-axis camera zoom factor. Values greater than <c>1</c> zoom in.
    /// </summary>
    public Vector2 Zoom;

    /// <summary>
    /// Number of screen pixels per 1.0 world unit at unit zoom.
    /// </summary>
    public float PixelsPerUnit;

    /// <summary>
    /// Non-zero when this camera is the active primary 2D camera.
    /// </summary>
    public byte IsPrimary;

    /// <summary>
    /// Creates a primary <see cref="Camera2D"/> with unit zoom and the specified pixels-per-unit scale.
    /// </summary>
    public static Camera2D CreatePrimary(float pixelsPerUnit = 32f, Vector2? zoom = null) => new()
    {
        Zoom = zoom ?? Vector2.One,
        PixelsPerUnit = pixelsPerUnit,
        IsPrimary = 1
    };

    /// <summary>
    /// Builds a 2D view-projection matrix transforming Y-up world coordinates into Y-down screen pixel coordinates.
    /// </summary>
    /// <param name="cameraWorldPosition">The camera's world-space position.</param>
    /// <param name="cameraRotationRadians">The camera's counter-clockwise world-space rotation in radians.</param>
    /// <param name="viewportWidth">The viewport width in pixels.</param>
    /// <param name="viewportHeight">The viewport height in pixels.</param>
    public readonly Matrix3x2 BuildViewMatrix(
        Vector2 cameraWorldPosition,
        float cameraRotationRadians,
        float viewportWidth,
        float viewportHeight)
    {
        float ppu = PixelsPerUnit > 0f ? PixelsPerUnit : 1f;
        float zoomX = Zoom.X > 0f ? Zoom.X : 1f;
        float zoomY = Zoom.Y > 0f ? Zoom.Y : 1f;

        Matrix3x2 m = Matrix3x2.CreateTranslation(-cameraWorldPosition);
        if (cameraRotationRadians != 0f)
        {
            m *= Matrix3x2.CreateRotation(-cameraRotationRadians);
        }
        // Flip Y from Y-up world space to Y-down screen pixel space.
        m *= Matrix3x2.CreateScale(zoomX * ppu, -zoomY * ppu);
        m *= Matrix3x2.CreateTranslation(viewportWidth * 0.5f, viewportHeight * 0.5f);
        return m;
    }

    /// <summary>
    /// Transforms a Y-up world position into Y-down screen pixel coordinates using this camera.
    /// </summary>
    public readonly Vector2 WorldToScreen(
        Vector2 worldPosition,
        Vector2 cameraWorldPosition,
        float cameraRotationRadians,
        float viewportWidth,
        float viewportHeight)
    {
        Matrix3x2 view = BuildViewMatrix(cameraWorldPosition, cameraRotationRadians, viewportWidth, viewportHeight);
        return Vector2.Transform(worldPosition, view);
    }
}
