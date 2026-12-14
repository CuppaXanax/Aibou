namespace Aibou.Surfaces;

/// <summary>
/// Represents a renderer-agnostic 2D pixel surface that can be composited in screen space or world space and receive pointer and focus events.
/// </summary>
public interface ISurface
{
    /// <summary>Gets the unique identifier of this surface.</summary>
    SurfaceId Id { get; }

    /// <summary>Gets the diagnostic name of this surface.</summary>
    string Name { get; }

    /// <summary>Gets the surface width in pixels.</summary>
    int Width { get; }

    /// <summary>Gets the surface height in pixels.</summary>
    int Height { get; }

    /// <summary>Gets how RGB channels relate to alpha in the RGBA8 pixel buffer (defaults to <see cref="SurfaceAlphaMode.Premultiplied"/>).</summary>
    SurfaceAlphaMode AlphaMode { get; }

    /// <summary>Gets a monotonically increasing content revision counter incremented whenever pixel data changes.</summary>
    ulong Version { get; }

    /// <summary>Gets a value indicating whether any pixel region has changed since the last <see cref="ConsumeDirtyRect"/> call.</summary>
    bool IsDirty { get; }

    /// <summary>Returns a read-only view of tightly packed RGBA8 pixels when the surface has CPU-readable storage.</summary>
    /// <returns>A read-only byte span of length <c>Width * Height * 4</c>, or an empty span when CPU pixels are unavailable.</returns>
    ReadOnlySpan<byte> ReadRgba8Pixels() => ReadOnlySpan<byte>.Empty;

    /// <summary>Returns the accumulated dirty pixel rectangle and clears the dirty flag.</summary>
    /// <returns>The union of all dirty rectangles recorded since the previous call, or <see cref="SurfaceDirtyRect.Empty"/> if clean.</returns>
    SurfaceDirtyRect ConsumeDirtyRect();

    /// <summary>Routes a surface-local pointer event to this surface.</summary>
    /// <param name="pointerEvent">The pointer event in surface-local pixel coordinates.</param>
    void HandlePointerEvent(in SurfacePointerEvent pointerEvent);

    /// <summary>Notifies this surface that it gained or lost compositor focus.</summary>
    /// <param name="hasFocus"><see langword="true"/> when the surface becomes focused; <see langword="false"/> when focus moves elsewhere or is cleared.</param>
    void HandleFocusChanged(bool hasFocus);

    /// <summary>Routes a keyboard press or release event to this focused surface.</summary>
    /// <param name="keyEvent">The keyboard event.</param>
    void HandleKeyEvent(in SurfaceKeyEvent keyEvent);

    /// <summary>Routes a committed text/IME input event to this focused surface.</summary>
    /// <param name="textEvent">The text input event.</param>
    void HandleTextInput(in SurfaceTextInputEvent textEvent);
}
