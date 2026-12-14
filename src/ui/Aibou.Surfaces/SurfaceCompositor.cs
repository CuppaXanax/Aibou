using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Platform;

namespace Aibou.Surfaces;

/// <summary>
/// Manages composited 2D screen-space and 3D world-space <see cref="SurfaceLayer"/> instances, performs allocation-free
/// hit-testing, routes pointer events, and tracks surface focus.
/// </summary>
public sealed class SurfaceCompositor
{
    private readonly List<SurfaceLayer> _layers = [];
    private readonly List<SurfaceLayer> _visibleLayers = [];
    private SurfaceLayer? _hoveredLayer;
    private SurfaceLayer? _capturedLayer;
    private MouseButton _capturedButton;

    /// <summary>Gets the total number of registered layers.</summary>
    public int LayerCount => _layers.Count;

    /// <summary>Gets the surface that currently holds pointer and keyboard focus, or <see langword="null"/> if none is focused.</summary>
    public ISurface? FocusedSurface { get; private set; }

    /// <summary>Gets the surface currently under the pointer, or <see langword="null"/> if none is hovered.</summary>
    public ISurface? HoveredSurface => _hoveredLayer?.Surface;

    /// <summary>Gets the surface that currently holds active pointer capture during a press/drag gesture, or <see langword="null"/> if none.</summary>
    public ISurface? CapturedSurface => _capturedLayer?.Surface;

    /// <summary>
    /// Adds a <see cref="SurfaceLayer"/> to the compositor.
    /// </summary>
    /// <param name="layer">The layer to add.</param>
    public void AddLayer(SurfaceLayer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        _layers.Add(layer);
        SortLayersInPlace();
    }

    /// <summary>
    /// Removes a <see cref="SurfaceLayer"/> from the compositor.
    /// </summary>
    /// <param name="layer">The layer to remove.</param>
    /// <returns><see langword="true"/> if the layer was removed; otherwise <see langword="false"/>.</returns>
    public bool RemoveLayer(SurfaceLayer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        bool removed = _layers.Remove(layer);
        if (removed)
        {
            CleanupRemovedSurface(layer.Surface);
        }

        return removed;
    }

    /// <summary>
    /// Removes the first layer whose backing surface matches <paramref name="surfaceId"/>.
    /// </summary>
    /// <param name="surfaceId">The surface identifier to remove.</param>
    /// <returns><see langword="true"/> if a matching layer was removed; otherwise <see langword="false"/>.</returns>
    public bool RemoveLayer(SurfaceId surfaceId)
    {
        for (int i = 0; i < _layers.Count; i++)
        {
            if (_layers[i].Surface.Id == surfaceId)
            {
                ISurface surface = _layers[i].Surface;
                _layers.RemoveAt(i);
                CleanupRemovedSurface(surface);
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Removes all layers and clears focus, hover, and pointer capture state.
    /// </summary>
    public void Clear()
    {
        _layers.Clear();
        _visibleLayers.Clear();
        SetHoveredLayer(null, 0f, 0f);
        _capturedLayer = null;
        SetFocusedSurface(null);
    }

    /// <summary>
    /// Explicitly sets or clears <see cref="FocusedSurface"/>, notifying the previous and new surfaces via <see cref="ISurface.HandleFocusChanged"/>.
    /// </summary>
    /// <param name="surface">The surface to focus, or <see langword="null"/> to clear focus.</param>
    public void SetFocusedSurface(ISurface? surface)
    {
        if (ReferenceEquals(FocusedSurface, surface))
        {
            return;
        }

        ISurface? previous = FocusedSurface;
        FocusedSurface = surface;
        previous?.HandleFocusChanged(false);
        surface?.HandleFocusChanged(true);
    }

    /// <summary>
    /// Returns all currently visible layers sorted in ascending <see cref="SurfaceLayer.ZOrder"/> with zero steady-state allocations.
    /// </summary>
    /// <returns>A read-only span of visible layers ordered back-to-front.</returns>
    public ReadOnlySpan<SurfaceLayer> GetVisibleLayers()
    {
        SortLayersInPlace();
        _visibleLayers.Clear();
        for (int i = 0; i < _layers.Count; i++)
        {
            SurfaceLayer layer = _layers[i];
            if (layer.Visible)
            {
                _visibleLayers.Add(layer);
            }
        }

        return CollectionsMarshal.AsSpan(_visibleLayers);
    }

    /// <summary>
    /// Performs top-down Z-order hit-testing against visible, interactive <see cref="SurfaceSpace.Screen2D"/> layers.
    /// </summary>
    /// <param name="screenPos">Pointer position in screen pixels.</param>
    /// <param name="result">When this method returns <see langword="true"/>, contains the hit layer and surface-local pixel coordinates.</param>
    /// <returns><see langword="true"/> if an interactive 2D layer was hit; otherwise <see langword="false"/>.</returns>
    public bool TryHitTest2D(Vector2 screenPos, out SurfaceHitResult result)
    {
        SortLayersInPlace();
        for (int i = _layers.Count - 1; i >= 0; i--)
        {
            SurfaceLayer layer = _layers[i];
            if (!layer.Visible || !layer.Interactive || layer.Space != SurfaceSpace.Screen2D)
            {
                continue;
            }

            Vector2 pos = layer.PositionPx;
            Vector2 size = layer.SizePx;
            if (size.X <= 0f || size.Y <= 0f)
            {
                continue;
            }

            float dx = screenPos.X - pos.X;
            float dy = screenPos.Y - pos.Y;
            if (dx < 0f || dy < 0f || dx >= size.X || dy >= size.Y)
            {
                continue;
            }

            float localX = (dx / size.X) * layer.Surface.Width;
            float localY = (dy / size.Y) * layer.Surface.Height;
            result = new SurfaceHitResult(layer, localX, localY, 0f);
            return true;
        }

        result = default;
        return false;
    }

    /// <summary>
    /// Performs closest ray-quad intersection hit-testing against visible, interactive <see cref="SurfaceSpace.World3D"/> layers.
    /// </summary>
    /// <param name="rayOrigin">Ray origin in world space (meters).</param>
    /// <param name="rayDirection">Ray direction in world space (need not be unit length).</param>
    /// <param name="result">When this method returns <see langword="true"/>, contains the closest hit layer, local pixel coordinates, and ray distance.</param>
    /// <returns><see langword="true"/> if an interactive 3D layer was intersected; otherwise <see langword="false"/>.</returns>
    public bool TryHitTest3D(Vector3 rayOrigin, Vector3 rayDirection, out SurfaceHitResult result)
    {
        float lenSq = rayDirection.LengthSquared();
        if (lenSq < 1e-12f)
        {
            result = default;
            return false;
        }

        Vector3 dir = rayDirection / MathF.Sqrt(lenSq);
        float bestDistance = float.PositiveInfinity;
        SurfaceHitResult bestHit = default;
        bool found = false;

        for (int i = 0; i < _layers.Count; i++)
        {
            SurfaceLayer layer = _layers[i];
            if (!layer.Visible || !layer.Interactive || layer.Space != SurfaceSpace.World3D)
            {
                continue;
            }

            SurfaceTransform3D transform = layer.Transform;
            float physicalWidth = transform.PhysicalSizeMeters.X;
            float physicalHeight = transform.PhysicalSizeMeters.Y;
            if (physicalWidth <= 0f || physicalHeight <= 0f)
            {
                continue;
            }

            Vector3 normal = Vector3.Transform(Vector3.UnitZ, transform.Rotation);
            float denom = Vector3.Dot(normal, dir);
            if (MathF.Abs(denom) < 1e-6f)
            {
                continue;
            }

            float distance = Vector3.Dot(transform.Position - rayOrigin, normal) / denom;
            if (distance < 0f || distance >= bestDistance)
            {
                continue;
            }

            Vector3 hitPoint = rayOrigin + (dir * distance);
            Vector3 offset = hitPoint - transform.Position;
            Vector3 right = Vector3.Transform(Vector3.UnitX, transform.Rotation);
            Vector3 up = Vector3.Transform(Vector3.UnitY, transform.Rotation);

            float halfWidth = physicalWidth * 0.5f;
            float halfHeight = physicalHeight * 0.5f;
            float localRight = Vector3.Dot(offset, right);
            float localUp = Vector3.Dot(offset, up);

            if (localRight < -halfWidth || localRight > halfWidth || localUp < -halfHeight || localUp > halfHeight)
            {
                continue;
            }

            float u = (localRight + halfWidth) / physicalWidth;
            float v = (halfHeight - localUp) / physicalHeight;
            float localX = u * layer.Surface.Width;
            float localY = v * layer.Surface.Height;

            bestDistance = distance;
            bestHit = new SurfaceHitResult(layer, localX, localY, distance);
            found = true;
        }

        result = bestHit;
        return found;
    }

    /// <summary>
    /// Hit-tests 2D screen-space layers at <paramref name="screenPos"/> and dispatches a pointer event to the topmost hit surface,
    /// maintaining <see cref="HoveredSurface"/> (<see cref="SurfacePointerEventKind.Enter"/>/<see cref="SurfacePointerEventKind.Leave"/>)
    /// and cross-surface <see cref="CapturedSurface"/> across press/drag/release gestures.
    /// </summary>
    /// <param name="screenPos">Pointer position in screen pixels.</param>
    /// <param name="kind">The kind of pointer event.</param>
    /// <param name="button">The mouse button associated with the event.</param>
    /// <param name="scrollDelta">The scroll wheel delta associated with the event.</param>
    /// <returns><see langword="true"/> if a layer received the event; otherwise <see langword="false"/>.</returns>
    public bool DispatchPointer2D(
        Vector2 screenPos,
        SurfacePointerEventKind kind,
        MouseButton button = MouseButton.Left,
        float scrollDelta = 0f)
    {
        if (_capturedLayer is not null && _capturedLayer.Space == SurfaceSpace.Screen2D)
        {
            if (kind == SurfacePointerEventKind.Down)
            {
                _capturedLayer = null;
            }
            else
            {
                SurfaceLayer captured = _capturedLayer;
                (float capX, float capY) = MapScreenToLayerLocal(screenPos, captured);
                SurfacePointerEvent capEv = new(kind, capX, capY, button, scrollDelta);
                captured.Surface.HandlePointerEvent(in capEv);

                if (kind == SurfacePointerEventKind.Up && button == _capturedButton)
                {
                    _capturedLayer = null;
                    if (TryHitTest2D(screenPos, out SurfaceHitResult postHit))
                    {
                        SetHoveredLayer(postHit.Layer, postHit.LocalX, postHit.LocalY);
                    }
                    else
                    {
                        SetHoveredLayer(null, capX, capY);
                    }
                }

                return true;
            }
        }

        if (!TryHitTest2D(screenPos, out SurfaceHitResult hit))
        {
            SetHoveredLayer(null, 0f, 0f);
            if (kind == SurfacePointerEventKind.Down)
            {
                SetFocusedSurface(null);
            }

            return false;
        }

        SetHoveredLayer(hit.Layer, hit.LocalX, hit.LocalY);

        if (kind == SurfacePointerEventKind.Down)
        {
            SetFocusedSurface(hit.Layer.Surface);
            _capturedLayer = hit.Layer;
            _capturedButton = button;
        }

        SurfacePointerEvent ev = new(kind, hit.LocalX, hit.LocalY, button, scrollDelta);
        hit.Layer.Surface.HandlePointerEvent(in ev);
        return true;
    }

    /// <summary>
    /// Hit-tests 3D world-space layers along a ray and dispatches a pointer event to the closest hit surface,
    /// maintaining <see cref="HoveredSurface"/> and <see cref="CapturedSurface"/> across press/drag/release gestures.
    /// </summary>
    /// <param name="rayOrigin">Ray origin in world space (meters).</param>
    /// <param name="rayDirection">Ray direction in world space.</param>
    /// <param name="kind">The kind of pointer event.</param>
    /// <param name="button">The mouse button associated with the event.</param>
    /// <param name="scrollDelta">The scroll wheel delta associated with the event.</param>
    /// <returns><see langword="true"/> if a layer received the event; otherwise <see langword="false"/>.</returns>
    public bool DispatchPointer3D(
        Vector3 rayOrigin,
        Vector3 rayDirection,
        SurfacePointerEventKind kind,
        MouseButton button = MouseButton.Left,
        float scrollDelta = 0f)
    {
        if (_capturedLayer is not null && _capturedLayer.Space == SurfaceSpace.World3D)
        {
            if (kind == SurfacePointerEventKind.Down)
            {
                _capturedLayer = null;
            }
            else
            {
                SurfaceLayer captured = _capturedLayer;
                (float capX, float capY) = ProjectRayToLayer3DUnclamped(rayOrigin, rayDirection, captured);
                SurfacePointerEvent capEv = new(kind, capX, capY, button, scrollDelta);
                captured.Surface.HandlePointerEvent(in capEv);

                if (kind == SurfacePointerEventKind.Up && button == _capturedButton)
                {
                    _capturedLayer = null;
                    if (TryHitTest3D(rayOrigin, rayDirection, out SurfaceHitResult postHit))
                    {
                        SetHoveredLayer(postHit.Layer, postHit.LocalX, postHit.LocalY);
                    }
                    else
                    {
                        SetHoveredLayer(null, capX, capY);
                    }
                }

                return true;
            }
        }

        if (!TryHitTest3D(rayOrigin, rayDirection, out SurfaceHitResult hit))
        {
            SetHoveredLayer(null, 0f, 0f);
            if (kind == SurfacePointerEventKind.Down)
            {
                SetFocusedSurface(null);
            }

            return false;
        }

        SetHoveredLayer(hit.Layer, hit.LocalX, hit.LocalY);

        if (kind == SurfacePointerEventKind.Down)
        {
            SetFocusedSurface(hit.Layer.Surface);
            _capturedLayer = hit.Layer;
            _capturedButton = button;
        }

        SurfacePointerEvent ev = new(kind, hit.LocalX, hit.LocalY, button, scrollDelta);
        hit.Layer.Surface.HandlePointerEvent(in ev);
        return true;
    }

    /// <summary>
    /// Routes a keyboard press or release event to <see cref="FocusedSurface"/>.
    /// </summary>
    /// <param name="keyEvent">The keyboard event.</param>
    /// <returns><see langword="true"/> if a focused surface received the event; otherwise <see langword="false"/>.</returns>
    public bool DispatchKey(in SurfaceKeyEvent keyEvent)
    {
        ISurface? focused = FocusedSurface;
        if (focused is null)
        {
            return false;
        }

        focused.HandleKeyEvent(in keyEvent);
        return true;
    }

    /// <summary>
    /// Routes a committed Unicode text/IME input event to <see cref="FocusedSurface"/>.
    /// </summary>
    /// <param name="textEvent">The text input event.</param>
    /// <returns><see langword="true"/> if a focused surface received the event; otherwise <see langword="false"/>.</returns>
    public bool DispatchTextInput(in SurfaceTextInputEvent textEvent)
    {
        ISurface? focused = FocusedSurface;
        if (focused is null || string.IsNullOrEmpty(textEvent.Text))
        {
            return false;
        }

        focused.HandleTextInput(in textEvent);
        return true;
    }

    /// <summary>Explicitly releases any active pointer capture.</summary>
    public void ReleasePointerCapture() => _capturedLayer = null;

    private void CleanupRemovedSurface(ISurface surface)
    {
        if (_hoveredLayer is not null && ReferenceEquals(_hoveredLayer.Surface, surface))
        {
            SetHoveredLayer(null, 0f, 0f);
        }

        if (_capturedLayer is not null && ReferenceEquals(_capturedLayer.Surface, surface))
        {
            _capturedLayer = null;
        }

        if (ReferenceEquals(FocusedSurface, surface))
        {
            SetFocusedSurface(null);
        }
    }

    private void SetHoveredLayer(SurfaceLayer? nextLayer, float localX, float localY)
    {
        if (ReferenceEquals(_hoveredLayer, nextLayer))
        {
            return;
        }

        SurfaceLayer? previous = _hoveredLayer;
        _hoveredLayer = nextLayer;

        if (previous is not null)
        {
            SurfacePointerEvent leave = new(SurfacePointerEventKind.Leave, localX, localY, MouseButton.Left, 0f);
            previous.Surface.HandlePointerEvent(in leave);
        }

        if (nextLayer is not null)
        {
            SurfacePointerEvent enter = new(SurfacePointerEventKind.Enter, localX, localY, MouseButton.Left, 0f);
            nextLayer.Surface.HandlePointerEvent(in enter);
        }
    }

    private static (float LocalX, float LocalY) MapScreenToLayerLocal(Vector2 screenPos, SurfaceLayer layer)
    {
        Vector2 size = layer.SizePx;
        if (size.X <= 0f || size.Y <= 0f)
        {
            return (0f, 0f);
        }

        float localX = ((screenPos.X - layer.PositionPx.X) / size.X) * layer.Surface.Width;
        float localY = ((screenPos.Y - layer.PositionPx.Y) / size.Y) * layer.Surface.Height;
        return (localX, localY);
    }

    private static (float LocalX, float LocalY) ProjectRayToLayer3DUnclamped(Vector3 rayOrigin, Vector3 rayDirection, SurfaceLayer layer)
    {
        float lenSq = rayDirection.LengthSquared();
        SurfaceTransform3D transform = layer.Transform;
        if (lenSq < 1e-12f || transform.PhysicalSizeMeters.X <= 0f || transform.PhysicalSizeMeters.Y <= 0f)
        {
            return (0f, 0f);
        }

        Vector3 dir = rayDirection / MathF.Sqrt(lenSq);
        Vector3 normal = Vector3.Transform(Vector3.UnitZ, transform.Rotation);
        float denom = Vector3.Dot(normal, dir);
        if (MathF.Abs(denom) < 1e-6f)
        {
            return (0f, 0f);
        }

        float distance = Vector3.Dot(transform.Position - rayOrigin, normal) / denom;
        Vector3 hitPoint = rayOrigin + (dir * distance);
        Vector3 offset = hitPoint - transform.Position;
        Vector3 right = Vector3.Transform(Vector3.UnitX, transform.Rotation);
        Vector3 up = Vector3.Transform(Vector3.UnitY, transform.Rotation);
        float halfW = transform.PhysicalSizeMeters.X * 0.5f;
        float halfH = transform.PhysicalSizeMeters.Y * 0.5f;
        float u = (Vector3.Dot(offset, right) + halfW) / transform.PhysicalSizeMeters.X;
        float v = (halfH - Vector3.Dot(offset, up)) / transform.PhysicalSizeMeters.Y;
        return (u * layer.Surface.Width, v * layer.Surface.Height);
    }

    private void SortLayersInPlace()
    {
        // Stable in-place insertion sort: O(n) and 0 B allocated when already sorted.
        for (int i = 1; i < _layers.Count; i++)
        {
            SurfaceLayer key = _layers[i];
            int keyZ = key.ZOrder;
            int j = i - 1;
            while (j >= 0 && _layers[j].ZOrder > keyZ)
            {
                _layers[j + 1] = _layers[j];
                j--;
            }

            _layers[j + 1] = key;
        }
    }
}
