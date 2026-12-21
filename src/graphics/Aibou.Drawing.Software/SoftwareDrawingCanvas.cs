using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Aibou.Drawing.Software;

/// <summary>Immediate-mode CPU drawing canvas backed by a managed software target.</summary>
[SuppressMessage("Reliability", "CA2213", Justification = "A canvas borrows its target and must not dispose caller-owned targets.")]
public sealed class SoftwareDrawingCanvas : IDrawingCanvas
{
    private readonly SoftwareDrawingDevice? _device;
    private readonly List<CanvasState> _states = [];
    private readonly List<LayerFrame> _layers = [];
    private readonly List<byte[]> _clipMasks = [];
    private SoftwareDrawingTarget _target;
    private CanvasState _state = new();
    private bool _disposed;

    internal SoftwareDrawingCanvas(SoftwareDrawingTarget target, SoftwareDrawingDevice? device)
    {
        _target = target;
        _device = device;
    }

    /// <inheritdoc />
    public float Opacity { get => _state.Opacity; set => _state.Opacity = Math.Clamp(value, 0, 1); }
    /// <inheritdoc />
    public DrawingBlendMode BlendMode { get => _state.BlendMode; set => _state.BlendMode = value; }
    /// <inheritdoc />
    public DrawingAntialiasMode AntialiasMode { get => _state.AntialiasMode; set => _state.AntialiasMode = value; }
    /// <inheritdoc />
    public DrawingSamplingMode SamplingMode { get => _state.SamplingMode; set => _state.SamplingMode = value; }

    /// <inheritdoc />
    public void Save()
    {
        ThrowIfDisposed();
        _states.Add(_state.Clone());
    }

    /// <inheritdoc />
    public void Restore()
    {
        ThrowIfDisposed();
        if (_states.Count == 0)
        {
            throw new InvalidOperationException("There is no saved drawing state.");
        }

        byte[]? previousClip = _state.Clip;
        _state = _states[^1];
        _states.RemoveAt(_states.Count - 1);
        ReleaseClipIfUnused(previousClip);
    }

    /// <inheritdoc />
    public void Translate(float x, float y) => Transform(Matrix3x2.CreateTranslation(x, y));
    /// <inheritdoc />
    public void Rotate(float radians) => Transform(Matrix3x2.CreateRotation(radians));
    /// <inheritdoc />
    public void Scale(float x, float y) => Transform(Matrix3x2.CreateScale(x, y));
    /// <inheritdoc />
    public void Skew(float xRadians, float yRadians) => Transform(new Matrix3x2(1, MathF.Tan(yRadians), MathF.Tan(xRadians), 1, 0, 0));
    /// <inheritdoc />
    public void SetTransform(Matrix3x2 transform)
    {
        ThrowIfDisposed();
        _state.Transform = transform;
    }
    /// <inheritdoc />
    public void Transform(Matrix3x2 transform)
    {
        ThrowIfDisposed();
        _state.Transform *= transform;
    }

    /// <inheritdoc />
    public void ClipRect(DrawingRect rect)
    {
        ThrowIfDisposed();
        byte[] mask = CreateClipMask((x, y) => ContainsRect(new Vector2(x, y), rect), rect);
        IntersectClip(mask);
    }

    /// <inheritdoc />
    public void ClipPath(DrawingPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        ThrowIfDisposed();
        DrawingContour[] contours = path.Contours;
        byte[] mask = CreateClipMask((x, y) => ContainsPath(contours, new Vector2(x, y), path.FillRule), path.Bounds);
        IntersectClip(mask);
    }

    /// <inheritdoc />
    public void PushLayer(in DrawingLayerDesc description)
    {
        ThrowIfDisposed();
        int stride = checked(_target.Width * SoftwareDrawingImage.BytesPerPixel(_target.PixelFormat));
        int length = SoftwareDrawingImage.GetRequiredLength(_target.Width, _target.Height, _target.PixelFormat, stride);
        byte[] layerBuffer = _device?.Rent(length) ?? new byte[length];
        Array.Clear(layerBuffer, 0, length);
        SoftwareDrawingImage layerImage = new(layerBuffer, _target.Width, _target.Height, stride, _target.PixelFormat, _target.AlphaMode);
        SoftwareDrawingTarget child = new(layerImage, _device);
        _layers.Add(new LayerFrame(_target, _state.Clone(), description, child, layerBuffer));
        _target = child;
        _state.Clip = null;
    }

    /// <inheritdoc />
    public void PopLayer()
    {
        ThrowIfDisposed();
        if (_layers.Count == 0)
        {
            throw new InvalidOperationException("There is no active layer.");
        }

        LayerFrame frame = _layers[^1];
        _layers.RemoveAt(_layers.Count - 1);
        byte[]? childClip = _state.Clip;
        ApplyEffect(frame.Target.Image, frame.Description.Effect);
        CompositeLayer(frame);
        _target.Dispose();
        _device?.Return(frame.PooledBuffer);
        _target = frame.Parent;
        _state = frame.ParentState;
        ReleaseClipIfUnused(childClip);
    }

    /// <inheritdoc />
    public void Clear(DrawingColor color)
    {
        ThrowIfDisposed();
        Span<byte> pixel = stackalloc byte[4];
        SoftwarePixelCodec.Write(color, pixel, _target.PixelFormat, _target.AlphaMode);
        int bpp = SoftwareDrawingImage.BytesPerPixel(_target.PixelFormat);
        Span<byte> buffer = _target.Image.Buffer.Span;
        for (int y = 0; y < _target.Height; y++)
        {
            Span<byte> row = buffer.Slice(y * _target.Image.RowStrideBytes, _target.Width * bpp);
            for (int x = 0; x < _target.Width; x++)
            {
                pixel[..bpp].CopyTo(row.Slice(x * bpp, bpp));
            }
        }
        _target.MarkDirty(new DrawingRect(0, 0, _target.Width, _target.Height));
    }

    /// <inheritdoc />
    public void FillRect(DrawingRect rect, DrawingBrush brush)
    {
        ArgumentNullException.ThrowIfNull(brush);
        ThrowIfDisposed();
        if (!Matrix3x2.Invert(_state.Transform, out Matrix3x2 inverse))
        {
            return;
        }

        Matrix3x2 brushInverse = GetBrushInverse(brush);
        DrawingRect bounds = TransformBounds(rect, _state.Transform);
        int left = Math.Clamp((int)MathF.Floor(bounds.X), 0, _target.Width);
        int top = Math.Clamp((int)MathF.Floor(bounds.Y), 0, _target.Height);
        int right = Math.Clamp((int)MathF.Ceiling(bounds.X + bounds.Width), 0, _target.Width);
        int bottom = Math.Clamp((int)MathF.Ceiling(bounds.Y + bounds.Height), 0, _target.Height);
        SoftwareDrawingImage? snapshotImage = null;
        byte[]? snapshotBuffer = null;
        if (brush.Kind == DrawingBrushKind.Image && brush.ImageSource is SoftwareDrawingImage sourceImage)
        {
            sourceImage.ThrowIfDisposed();
            if (SoftwareDrawingImage.StorageAliases(sourceImage, _target.Image))
            {
                snapshotBuffer = _device?.Rent(sourceImage.Buffer.Length) ?? new byte[sourceImage.Buffer.Length];
                sourceImage.Buffer.Span.CopyTo(snapshotBuffer);
                snapshotImage = new SoftwareDrawingImage(snapshotBuffer, sourceImage.Width, sourceImage.Height, sourceImage.RowStrideBytes, sourceImage.PixelFormat, sourceImage.AlphaMode);
            }
        }
        try
        {
            for (int y = top; y < bottom; y++)
            {
                for (int x = left; x < right; x++)
                {
                    int pixelIndex = y * _target.Width + x;
                    byte[]? clip = _state.Clip;
                    if (clip is not null && clip[pixelIndex] == 0)
                    {
                        continue;
                    }

                    int hit = 0;
                    if (_state.AntialiasMode == DrawingAntialiasMode.PerPrimitive)
                    {
                        for (int sy = 0; sy < 4; sy++)
                        {
                            for (int sx = 0; sx < 4; sx++)
                            {
                                if (ContainsRect(Vector2.Transform(new Vector2(x + (sx + .5f) * .25f, y + (sy + .5f) * .25f), inverse), rect))
                                {
                                    hit++;
                                }
                            }
                        }
                    }
                    else if (ContainsRect(Vector2.Transform(new Vector2(x + .5f, y + .5f), inverse), rect))
                    {
                        hit = 16;
                    }

                    float coverage = hit / 16f;
                    if (clip is not null)
                    {
                        coverage *= clip[pixelIndex] / 255f;
                    }

                    if (coverage > 0)
                    {
                        Composite(x, y, SampleBrush(brush, Vector2.Transform(new Vector2(x + .5f, y + .5f), inverse), brushInverse, snapshotImage), coverage);
                    }
                }
            }

            _target.MarkDirty(bounds);
        }
        finally
        {
            snapshotImage?.Dispose();
            if (snapshotBuffer is not null)
            {
                _device?.Return(snapshotBuffer);
            }
        }
    }

    /// <inheritdoc />
    public void StrokeRect(DrawingRect rect, DrawingBrush brush, in DrawingStrokeStyle style)
    {
        DrawingPath path = DrawingPath.CreateRect(rect);
        StrokePath(path, brush, style);
    }

    /// <inheritdoc />
    public void FillRoundedRect(DrawingRoundedRect rect, DrawingBrush brush) => FillPath(DrawingPath.CreateRoundedRect(rect), brush);
    /// <inheritdoc />
    public void StrokeRoundedRect(DrawingRoundedRect rect, DrawingBrush brush, in DrawingStrokeStyle style) => StrokePath(DrawingPath.CreateRoundedRect(rect), brush, style);
    /// <inheritdoc />
    public void FillEllipse(DrawingEllipse ellipse, DrawingBrush brush) => FillPath(DrawingPath.CreateEllipse(ellipse), brush);
    /// <inheritdoc />
    public void StrokeEllipse(DrawingEllipse ellipse, DrawingBrush brush, in DrawingStrokeStyle style) => StrokePath(DrawingPath.CreateEllipse(ellipse), brush, style);
    /// <inheritdoc />
    public void DrawLine(Vector2 start, Vector2 end, DrawingBrush brush, in DrawingStrokeStyle style) => StrokePath(DrawingPath.CreatePolyline([start, end]), brush, style);

    /// <inheritdoc />
    public void FillPath(DrawingPath path, DrawingBrush brush)
        => FillPath(path, brush, null);

    /// <inheritdoc />
    public void FillPath(DrawingPath path, DrawingBrush brush, DrawingMesh2D? preTessellatedMesh)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(brush);
        ThrowIfDisposed();
        if (preTessellatedMesh is not null)
        {
            if (preTessellatedMesh.Indices.Length < 3)
            {
                return;
            }

            DrawMeshPrimitive(preTessellatedMesh, brush);
            return;
        }
        DrawingContour[] contours = path.Contours;
        DrawPrimitive(point => ContainsPath(contours, point, path.FillRule), path.Bounds, brush);
    }

    /// <inheritdoc />
    public void StrokePath(DrawingPath path, DrawingBrush brush, in DrawingStrokeStyle style)
        => StrokePath(path, brush, style, null);

    /// <inheritdoc />
    public void StrokePath(DrawingPath path, DrawingBrush brush, in DrawingStrokeStyle style, DrawingMesh2D? preTessellatedMesh)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(brush);
        ThrowIfDisposed();
        DrawingMesh2D mesh = preTessellatedMesh ?? DrawingPathTessellator.TessellateStroke(path, style);
        if (mesh.Indices.Length < 3)
        {
            return;
        }

        DrawMeshPrimitive(mesh, brush);
    }

    /// <inheritdoc />
    public void DrawImage(IDrawingImage image, DrawingRect source, DrawingRect destination, float opacity = 1)
    {
        ArgumentNullException.ThrowIfNull(image);
        ThrowIfDisposed();
        if (image is not SoftwareDrawingImage sourceImage)
        {
            throw new ArgumentException("Only software images can be sampled.", nameof(image));
        }

        sourceImage.ThrowIfDisposed();
        if (destination.Width == 0 || destination.Height == 0 || source.Width == 0 || source.Height == 0)
        {
            return;
        }

        Matrix3x2 inverse = _state.Transform;
        if (!Matrix3x2.Invert(inverse, out inverse))
        {
            return;
        }

        bool alias = SoftwareDrawingImage.StorageAliases(sourceImage, _target.Image);
        byte[]? snapshot = null;
        SoftwareDrawingImage samplingImage = sourceImage;
        if (alias)
        {
            snapshot = _device?.Rent(sourceImage.Buffer.Length) ?? new byte[sourceImage.Buffer.Length];
            sourceImage.Buffer.Span.CopyTo(snapshot);
            samplingImage = new SoftwareDrawingImage(snapshot, sourceImage.Width, sourceImage.Height, sourceImage.RowStrideBytes, sourceImage.PixelFormat, sourceImage.AlphaMode);
        }
        using SoftwareDrawingImage? snapshotImage = alias ? (SoftwareDrawingImage)samplingImage : null;
        DrawingRect bounds = TransformBounds(destination, _state.Transform);
        try
        {
            _rasterPredicate = point => ContainsRect(point, destination);
            Raster(bounds, inverse, (px, py, coverage) =>
            {
                Vector2 p = Vector2.Transform(new Vector2(px + .5f, py + .5f), inverse);
                float u = (p.X - destination.X) / destination.Width, v = (p.Y - destination.Y) / destination.Height;
                if (u < 0 || u >= 1 || v < 0 || v >= 1)
                {
                    return;
                }

                DrawingColor color = SampleImage(samplingImage, source.X + u * source.Width, source.Y + v * source.Height, _state.SamplingMode);
                color = new DrawingColor(color.R, color.G, color.B, color.A * Math.Clamp(opacity, 0, 1));
                Composite(px, py, color, coverage);
            });
            _target.MarkDirty(bounds);
        }
        finally
        {
            if (snapshot is not null)
            {
                _device?.Return(snapshot);
            }
        }
    }

    /// <inheritdoc />
    public void DrawGlyphRun(DrawingGlyphRun glyphRun, Vector2 origin, DrawingBrush brush)
    {
        ArgumentNullException.ThrowIfNull(glyphRun);
        ArgumentNullException.ThrowIfNull(brush);
        DrawingGlyphCacheVariant variant = new(variations: glyphRun.Variations);
        foreach (DrawingPositionedGlyph glyph in glyphRun.Glyphs.Span)
        {
            DrawingPath? CreateOutline(float quantizedFontSize)
            {
                DrawingPathBuilder builder = new();
                bool found = glyphRun.FontFace is IDrawingVariableFontFace variable
                    ? variable.TryGetGlyphOutline(glyph.GlyphId, quantizedFontSize, glyphRun.Variations, builder)
                    : glyphRun.FontFace.TryGetGlyphOutline(glyph.GlyphId, quantizedFontSize, builder);
                return found ? builder.Build() : null;
            }
            DrawingPath? outline = _device is null ? CreateOutline(glyphRun.FontSize) :
                _device.GlyphCache.GetOrCreateOutline(glyphRun.FontFace, glyph.GlyphId, glyphRun.FontSize, variant, CreateOutline);
            if (outline is null)
            {
                continue;
            }

            DrawingMesh2D? mesh = _device is null ? DrawingPathTessellator.TessellateFill(outline) :
                _device.GlyphCache.GetOrCreateMesh(glyphRun.FontFace, glyph.GlyphId, glyphRun.FontSize, variant,
                    () => DrawingPathTessellator.TessellateFill(outline));
            Matrix3x2 translation = Matrix3x2.CreateTranslation(origin + glyph.Position);
            FillPath(outline.Transform(translation), brush, mesh?.Transform(translation));
        }
    }

    /// <inheritdoc />
    public void DrawDisplayList(DrawingDisplayList displayList)
    {
        ArgumentNullException.ThrowIfNull(displayList);
        ThrowIfDisposed();
        if (_device?.DisplayListCache is DrawingDisplayListCache cache)
        {
            displayList.Replay(this, cache, Matrix3x2.Identity);
        }
        else
        {
            displayList.Replay(this);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        while (_layers.Count > 0)
        {
            PopLayer();
        }

        _disposed = true;
        _states.Clear();
        foreach (byte[] mask in _clipMasks)
        {
            _device?.Return(mask);
        }

        _clipMasks.Clear();
    }

    private void DrawPrimitive(Func<Vector2, bool> contains, DrawingRect localBounds, DrawingBrush brush)
    {
        ThrowIfDisposed();
        if (!Matrix3x2.Invert(_state.Transform, out Matrix3x2 inverse))
        {
            return;
        }

        Matrix3x2 brushInverse = GetBrushInverse(brush);
        _rasterPredicate = contains;
        DrawingRect bounds = TransformBounds(localBounds, _state.Transform);
        SoftwareDrawingImage? snapshotImage = null;
        byte[]? snapshotBuffer = null;
        if (brush.Kind == DrawingBrushKind.Image && brush.ImageSource is SoftwareDrawingImage sourceImage)
        {
            sourceImage.ThrowIfDisposed();
            if (SoftwareDrawingImage.StorageAliases(sourceImage, _target.Image))
            {
                snapshotBuffer = _device?.Rent(sourceImage.Buffer.Length) ?? new byte[sourceImage.Buffer.Length];
                sourceImage.Buffer.Span.CopyTo(snapshotBuffer);
                snapshotImage = new SoftwareDrawingImage(snapshotBuffer, sourceImage.Width, sourceImage.Height, sourceImage.RowStrideBytes, sourceImage.PixelFormat, sourceImage.AlphaMode);
            }
        }
        try
        {
            Raster(bounds, inverse, (x, y, coverage) =>
            {
                DrawingColor color = SampleBrush(brush, Vector2.Transform(new Vector2(x + .5f, y + .5f), inverse), brushInverse, snapshotImage);
                Composite(x, y, color, coverage);
            });
            _target.MarkDirty(bounds);
        }
        finally
        {
            snapshotImage?.Dispose();
            if (snapshotBuffer is not null)
            {
                _device?.Return(snapshotBuffer);
            }
        }
    }

    private void DrawMeshPrimitive(DrawingMesh2D mesh, DrawingBrush brush)
    {
        if (!Matrix3x2.Invert(_state.Transform, out Matrix3x2 inverse))
        {
            return;
        }

        Vector2[] vertices = mesh.Vertices;
        int[] indices = mesh.Indices;
        Vector2[] deviceVertices = ArrayPool<Vector2>.Shared.Rent(vertices.Length);
        ushort[] mask = Array.Empty<ushort>();
        SoftwareDrawingImage? snapshotImage = null;
        byte[]? snapshotBuffer = null;
        try
        {
            float minX = float.PositiveInfinity, minY = float.PositiveInfinity;
            float maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector2 point = Vector2.Transform(vertices[i], _state.Transform);
                deviceVertices[i] = point;
                minX = MathF.Min(minX, point.X);
                minY = MathF.Min(minY, point.Y);
                maxX = MathF.Max(maxX, point.X);
                maxY = MathF.Max(maxY, point.Y);
            }

            int left = Math.Clamp((int)MathF.Floor(minX), 0, _target.Width);
            int top = Math.Clamp((int)MathF.Floor(minY), 0, _target.Height);
            int right = Math.Clamp((int)MathF.Ceiling(maxX), 0, _target.Width);
            int bottom = Math.Clamp((int)MathF.Ceiling(maxY), 0, _target.Height);
            int width = right - left, height = bottom - top;
            if (width <= 0 || height <= 0)
            {
                return;
            }

            int maskLength = checked(width * height);
            mask = ArrayPool<ushort>.Shared.Rent(maskLength);
            mask.AsSpan(0, maskLength).Clear();
            Matrix3x2 brushInverse = GetBrushInverse(brush);

            if (brush.Kind == DrawingBrushKind.Image && brush.ImageSource is SoftwareDrawingImage sourceImage)
            {
                sourceImage.ThrowIfDisposed();
                if (SoftwareDrawingImage.StorageAliases(sourceImage, _target.Image))
                {
                    snapshotBuffer = _device?.Rent(sourceImage.Buffer.Length) ?? new byte[sourceImage.Buffer.Length];
                    sourceImage.Buffer.Span.CopyTo(snapshotBuffer);
                    snapshotImage = new SoftwareDrawingImage(snapshotBuffer, sourceImage.Width, sourceImage.Height,
                        sourceImage.RowStrideBytes, sourceImage.PixelFormat, sourceImage.AlphaMode);
                }
            }

            bool antialias = _state.AntialiasMode == DrawingAntialiasMode.PerPrimitive;
            for (int triangle = 0; triangle + 2 < indices.Length; triangle += 3)
            {
                Vector2 a = deviceVertices[indices[triangle]];
                Vector2 b = deviceVertices[indices[triangle + 1]];
                Vector2 c = deviceVertices[indices[triangle + 2]];
                Vector2 ab = b - a, bc = c - b, ca = a - c;
                if (Cross(ab, c - a) == 0)
                {
                    continue;
                }

                int triangleLeft = Math.Max(left, (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X))));
                int triangleTop = Math.Max(top, (int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y))));
                int triangleRight = Math.Min(right, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))));
                int triangleBottom = Math.Min(bottom, (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y))));
                for (int y = triangleTop; y < triangleBottom; y++)
                {
                    for (int x = triangleLeft; x < triangleRight; x++)
                    {
                        int localIndex = (y - top) * width + x - left;
                        if (antialias)
                        {
                            ushort hits = 0;
                            for (int sy = 0; sy < 4; sy++)
                            {
                                for (int sx = 0; sx < 4; sx++)
                                {
                                    Vector2 point = new(x + (sx + .5f) * .25f, y + (sy + .5f) * .25f);
                                    float edgeAB = Cross(ab, point - a);
                                    float edgeBC = Cross(bc, point - b);
                                    float edgeCA = Cross(ca, point - c);
                                    if ((edgeAB >= 0 && edgeBC >= 0 && edgeCA >= 0) ||
                                        (edgeAB <= 0 && edgeBC <= 0 && edgeCA <= 0))
                                    {
                                        hits |= (ushort)(1 << (sy * 4 + sx));
                                    }
                                }
                            }

                            mask[localIndex] |= hits;
                        }
                        else
                        {
                            Vector2 point = new(x + .5f, y + .5f);
                            float edgeAB = Cross(ab, point - a);
                            float edgeBC = Cross(bc, point - b);
                            float edgeCA = Cross(ca, point - c);
                            if ((edgeAB >= 0 && edgeBC >= 0 && edgeCA >= 0) ||
                                (edgeAB <= 0 && edgeBC <= 0 && edgeCA <= 0))
                            {
                                mask[localIndex] = ushort.MaxValue;
                            }
                        }
                    }
                }
            }

            byte[]? clip = _state.Clip;
            Span<ushort> coverageMask = mask.AsSpan(0, maskLength);
            for (int y = top; y < bottom; y++)
            {
                for (int x = left; x < right; x++)
                {
                    int pixelIndex = y * _target.Width + x;
                    if (clip is not null && clip[pixelIndex] == 0)
                    {
                        continue;
                    }

                    ushort bits = coverageMask[(y - top) * width + x - left];
                    if (bits == 0)
                    {
                        continue;
                    }

                    float coverage = antialias ? BitOperations.PopCount((uint)bits) / 16f : 1f;
                    if (clip is not null)
                    {
                        coverage *= clip[pixelIndex] / 255f;
                    }

                    Vector2 localPoint = Vector2.Transform(new Vector2(x + .5f, y + .5f), inverse);
                    Composite(x, y, SampleBrush(brush, localPoint, brushInverse, snapshotImage), coverage);
                }
            }

            _target.MarkDirty(new DrawingRect(left, top, width, height));
        }
        finally
        {
            snapshotImage?.Dispose();
            if (snapshotBuffer is not null)
            {
                _device?.Return(snapshotBuffer);
            }

            if (mask.Length != 0)
            {
                ArrayPool<ushort>.Shared.Return(mask);
            }

            ArrayPool<Vector2>.Shared.Return(deviceVertices);
        }
    }

    private void Raster(DrawingRect bounds, Matrix3x2 inverse, Action<int, int, float> paint)
    {
        int left = Math.Clamp((int)MathF.Floor(bounds.X), 0, _target.Width);
        int top = Math.Clamp((int)MathF.Floor(bounds.Y), 0, _target.Height);
        int right = Math.Clamp((int)MathF.Ceiling(bounds.X + bounds.Width), 0, _target.Width);
        int bottom = Math.Clamp((int)MathF.Ceiling(bounds.Y + bounds.Height), 0, _target.Height);
        for (int y = top; y < bottom; y++)
        {
            for (int x = left; x < right; x++)
            {
                int pixelIndex = y * _target.Width + x;
                byte[]? clip = _state.Clip;
                if (clip is not null && clip[pixelIndex] == 0)
                {
                    continue;
                }

                float coverage = _state.AntialiasMode == DrawingAntialiasMode.PerPrimitive
                ? MeasureCoverage(x, y, inverse, _rasterPredicate)
                : (_rasterPredicate(Vector2.Transform(new Vector2(x + .5f, y + .5f), inverse)) ? 1 : 0);
                if (clip is not null)
                {
                    coverage *= clip[pixelIndex] / 255f;
                }

                if (coverage > 0)
                {
                    paint(x, y, coverage);
                }
            }
        }
    }

    private Func<Vector2, bool> _rasterPredicate = static _ => true;

    private static float MeasureCoverage(int x, int y, Matrix3x2 inverse, Func<Vector2, bool> contains)
    {
        int count = 0;
        for (int sy = 0; sy < 4; sy++)
        {
            for (int sx = 0; sx < 4; sx++)
            {
                if (contains(Vector2.Transform(new Vector2(x + (sx + .5f) * .25f, y + (sy + .5f) * .25f), inverse)))
                {
                    count++;
                }
            }
        }

        return count / 16f;
    }

    private byte[] CreateClipMask(Func<float, float, bool> contains, DrawingRect localBounds)
    {
        int width = _target.Width, height = _target.Height;
        byte[] result = _device?.Rent(checked(width * height)) ?? new byte[checked(width * height)];
        Array.Clear(result);
        _clipMasks.Add(result);
        if (!Matrix3x2.Invert(_state.Transform, out Matrix3x2 inverse))
        {
            return result;
        }

        DrawingRect bounds = TransformBounds(localBounds, _state.Transform);
        int left = Math.Clamp((int)MathF.Floor(bounds.X), 0, width);
        int top = Math.Clamp((int)MathF.Floor(bounds.Y), 0, height);
        int right = Math.Clamp((int)MathF.Ceiling(bounds.X + bounds.Width), 0, width);
        int bottom = Math.Clamp((int)MathF.Ceiling(bounds.Y + bounds.Height), 0, height);
        for (int y = top; y < bottom; y++)
        {
            for (int x = left; x < right; x++)
            {
                int count = 0;
                if (_state.AntialiasMode == DrawingAntialiasMode.PerPrimitive)
                {
                    for (int sy = 0; sy < 4; sy++)
                    {
                        for (int sx = 0; sx < 4; sx++)
                        {
                            Vector2 p = Vector2.Transform(new Vector2(x + (sx + .5f) * .25f, y + (sy + .5f) * .25f), inverse);
                            if (contains(p.X, p.Y))
                            {
                                count++;
                            }
                        }
                    }
                }
                else if (contains(Vector2.Transform(new Vector2(x + .5f, y + .5f), inverse).X, Vector2.Transform(new Vector2(x + .5f, y + .5f), inverse).Y))
                {
                    count = 16;
                }

                result[y * width + x] = (byte)(count * 255 / 16);
            }
        }

        return result;
    }

    private void IntersectClip(byte[] mask)
    {
        if (_state.Clip is null)
        {
            _state.Clip = mask;
        }
        else
        {
            byte[] previousClip = _state.Clip;
            int length = checked(_target.Width * _target.Height);
            for (int i = 0; i < length; i++)
            {
                mask[i] = (byte)(mask[i] * previousClip[i] / 255);
            }

            _state.Clip = mask;
            ReleaseClipIfUnused(previousClip);
        }
    }

    private void ReleaseClipIfUnused(byte[]? clip)
    {
        if (clip is null || ReferenceEquals(_state.Clip, clip))
        {
            return;
        }

        foreach (CanvasState state in _states)
        {
            if (ReferenceEquals(state.Clip, clip))
            {
                return;
            }
        }

        foreach (LayerFrame layer in _layers)
        {
            if (ReferenceEquals(layer.ParentState.Clip, clip))
            {
                return;
            }
        }

        if (_clipMasks.Remove(clip))
        {
            _device?.Return(clip);
        }
    }

    private static DrawingRect BoundsOf(ReadOnlySpan<Vector2> vertices)
    {
        if (vertices.IsEmpty)
        {
            return default;
        }

        float minX = vertices[0].X, maxX = minX, minY = vertices[0].Y, maxY = minY;
        foreach (Vector2 vertex in vertices)
        {
            minX = MathF.Min(minX, vertex.X);
            maxX = MathF.Max(maxX, vertex.X);
            minY = MathF.Min(minY, vertex.Y);
            maxY = MathF.Max(maxY, vertex.Y);
        }
        return new DrawingRect(minX, minY, maxX - minX, maxY - minY);
    }

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

    private void Composite(int x, int y, DrawingColor source, float coverage)
    {
        float opacity = Math.Clamp(_state.Opacity, 0, 1);
        float factor = opacity * Math.Clamp(coverage, 0, 1);
        float alpha = Math.Clamp(source.A, 0, 1) * opacity;
        DrawingColor src = new(source.R * alpha, source.G * alpha, source.B * alpha, alpha);
        Span<byte> pixel = _target.Image.Buffer.Span.Slice(y * _target.Image.RowStrideBytes + x * SoftwareDrawingImage.BytesPerPixel(_target.PixelFormat), SoftwareDrawingImage.BytesPerPixel(_target.PixelFormat));
        DrawingColor dst = SoftwarePixelCodec.Read(pixel, _target.PixelFormat, _target.AlphaMode).ToPremultiplied();
        DrawingColor result;
        if (_state.BlendMode == DrawingBlendMode.Source)
        {
            result = Lerp(dst, src, coverage);
        }
        else if (_state.BlendMode == DrawingBlendMode.Clear)
        {
            result = new DrawingColor(dst.R * (1 - factor), dst.G * (1 - factor), dst.B * (1 - factor), dst.A * (1 - factor));
        }
        else if (_state.BlendMode is DrawingBlendMode.SourceIn or DrawingBlendMode.SourceOut or DrawingBlendMode.DestinationIn or DrawingBlendMode.DestinationOut)
        {
            result = Lerp(dst, Blend(src, dst, _state.BlendMode), coverage);
        }
        else
        {
            src = new DrawingColor(src.R * coverage, src.G * coverage, src.B * coverage, src.A * coverage);
            result = Blend(src, dst, _state.BlendMode);
        }
        SoftwarePixelCodec.Write(result.ToStraight(), pixel, _target.PixelFormat, _target.AlphaMode);
    }

    private static Matrix3x2 GetBrushInverse(DrawingBrush brush) =>
        Matrix3x2.Invert(brush.Transform, out Matrix3x2 inverse) ? inverse : Matrix3x2.Identity;

    private DrawingColor SampleBrush(DrawingBrush brush, Vector2 point, Matrix3x2 inverse, SoftwareDrawingImage? imageOverride = null)
    {
        point = Vector2.Transform(point, inverse);
        DrawingColor color;
        switch (brush.Kind)
        {
            case DrawingBrushKind.Solid:
                color = brush.Color;
                break;
            case DrawingBrushKind.LinearGradient:
                {
                    Vector2 line = brush.End - brush.Start;
                    float t = line.LengthSquared() == 0 ? 0 : Vector2.Dot(point - brush.Start, line) / line.LengthSquared();
                    color = SampleGradient(brush, t);
                    break;
                }
            case DrawingBrushKind.RadialGradient:
                color = SampleGradient(brush, brush.Radius == 0 ? 0 : Vector2.Distance(point, brush.Start) / brush.Radius);
                break;
            case DrawingBrushKind.Image:
                color = (imageOverride ?? brush.ImageSource as SoftwareDrawingImage) is SoftwareDrawingImage image ? SampleImage(image, point.X, point.Y, _state.SamplingMode, brush.ExtendMode) : DrawingColor.Transparent;
                break;
            default:
                color = DrawingColor.Transparent;
                break;
        }
        return new DrawingColor(color.R, color.G, color.B, color.A * Math.Clamp(brush.Opacity, 0, 1));
    }

    private static DrawingColor SampleGradient(DrawingBrush brush, float t)
    {
        t = Extend(t, brush.ExtendMode);
        ReadOnlySpan<DrawingGradientStop> stops = brush.Stops.Span;
        if (stops.Length == 0)
        {
            return DrawingColor.Transparent;
        }

        if (t <= stops[0].Offset)
        {
            return stops[0].Color;
        }

        for (int i = 1; i < stops.Length; i++)
        {
            if (t > stops[i].Offset)
            {
                continue;
            }

            DrawingGradientStop a = stops[i - 1], b = stops[i];
            float mix = b.Offset == a.Offset ? 0 : (t - a.Offset) / (b.Offset - a.Offset);
            return LerpPremultiplied(a.Color, b.Color, mix);
        }
        return stops[^1].Color;
    }

    private static DrawingColor SampleImage(SoftwareDrawingImage image, float x, float y, DrawingSamplingMode mode, DrawingExtendMode extendMode = DrawingExtendMode.Clamp)
    {
        if (mode == DrawingSamplingMode.Nearest)
        {
            int ix = ExtendIndex((int)MathF.Floor(x), image.Width, extendMode), iy = ExtendIndex((int)MathF.Floor(y), image.Height, extendMode);
            int bpp = SoftwareDrawingImage.BytesPerPixel(image.PixelFormat);
            return SoftwarePixelCodec.Read(image.Buffer.Span.Slice(iy * image.RowStrideBytes + ix * bpp, bpp), image.PixelFormat, image.AlphaMode);
        }
        float fx = x - .5f, fy = y - .5f;
        int x0 = (int)MathF.Floor(fx), y0 = (int)MathF.Floor(fy);
        float tx = fx - x0, ty = fy - y0;
        DrawingColor c00 = ReadExtended(image, x0, y0, extendMode), c10 = ReadExtended(image, x0 + 1, y0, extendMode);
        DrawingColor c01 = ReadExtended(image, x0, y0 + 1, extendMode), c11 = ReadExtended(image, x0 + 1, y0 + 1, extendMode);
        return LerpPremultiplied(LerpPremultiplied(c00, c10, tx), LerpPremultiplied(c01, c11, tx), ty);
    }

    private static DrawingColor ReadExtended(SoftwareDrawingImage image, int x, int y, DrawingExtendMode mode)
    {
        x = ExtendIndex(x, image.Width, mode);
        y = ExtendIndex(y, image.Height, mode);
        int bpp = SoftwareDrawingImage.BytesPerPixel(image.PixelFormat);
        return SoftwarePixelCodec.Read(image.Buffer.Span.Slice(y * image.RowStrideBytes + x * bpp, bpp), image.PixelFormat, image.AlphaMode);
    }

    private static int ExtendIndex(int value, int length, DrawingExtendMode mode)
    {
        if (mode == DrawingExtendMode.Clamp)
        {
            return Math.Clamp(value, 0, length - 1);
        }

        int period = mode == DrawingExtendMode.Mirror ? length * 2 : length;
        int wrapped = (value % period + period) % period;
        return mode == DrawingExtendMode.Mirror && wrapped >= length ? period - 1 - wrapped : wrapped;
    }

    private static DrawingColor ReadClamped(SoftwareDrawingImage image, int x, int y)
    {
        x = Math.Clamp(x, 0, image.Width - 1);
        y = Math.Clamp(y, 0, image.Height - 1);
        int bpp = SoftwareDrawingImage.BytesPerPixel(image.PixelFormat);
        return SoftwarePixelCodec.Read(image.Buffer.Span.Slice(y * image.RowStrideBytes + x * bpp, bpp), image.PixelFormat, image.AlphaMode);
    }

    private static void CompositeLayer(LayerFrame frame)
    {
        SoftwareDrawingImage source = frame.Target.Image, destination = frame.Parent.Image;
        if (frame.Target.DirtyBounds is not DrawingRect layerBounds)
        {
            return;
        }

        DrawingRect compositeBounds = layerBounds;
        if (frame.Description.Effect is DrawingImageEffect effect)
        {
            float radius = MathF.Max(0, effect.Radius);
            compositeBounds = effect.Kind switch
            {
                DrawingImageEffectKind.GaussianBlur => layerBounds.Inflate(radius),
                DrawingImageEffectKind.DropShadow => layerBounds.Union(new DrawingRect(
                    layerBounds.X + effect.Offset.X - radius, layerBounds.Y + effect.Offset.Y - radius,
                    layerBounds.Width + radius * 2, layerBounds.Height + radius * 2)),
                _ => layerBounds
            };
        }
        int left = Math.Clamp((int)MathF.Floor(compositeBounds.X), 0, destination.Width);
        int top = Math.Clamp((int)MathF.Floor(compositeBounds.Y), 0, destination.Height);
        int right = Math.Clamp((int)MathF.Ceiling(compositeBounds.X + compositeBounds.Width), 0, destination.Width);
        int bottom = Math.Clamp((int)MathF.Ceiling(compositeBounds.Y + compositeBounds.Height), 0, destination.Height);
        int bpp = SoftwareDrawingImage.BytesPerPixel(destination.PixelFormat);
        for (int y = top; y < bottom; y++)
        {
            for (int x = left; x < right; x++)
            {
                float clipCoverage = frame.ParentState.Clip is null ? 1 : frame.ParentState.Clip[y * destination.Width + x] / 255f;
                if (clipCoverage <= 0)
                {
                    continue;
                }

                Span<byte> srcPixel = source.Buffer.Span.Slice(y * source.RowStrideBytes + x * bpp, bpp);
                DrawingColor src = SoftwarePixelCodec.Read(srcPixel, source.PixelFormat, source.AlphaMode);
                if (frame.Description.Mask is SoftwareDrawingImage mask)
                {
                    DrawingColor m = ReadClamped(mask, x, y);
                    float amount = frame.Description.MaskMode == DrawingMaskMode.Alpha ? m.A : .2126f * m.R + .7152f * m.G + .0722f * m.B;
                    src = new DrawingColor(src.R, src.G, src.B, src.A * amount);
                }
                Span<byte> dstPixel = destination.Buffer.Span.Slice(y * destination.RowStrideBytes + x * bpp, bpp);
                DrawingColor dst = SoftwarePixelCodec.Read(dstPixel, destination.PixelFormat, destination.AlphaMode).ToPremultiplied();
                float opacity = Math.Clamp(frame.Description.Opacity, 0, 1);
                src = new DrawingColor(src.R, src.G, src.B, src.A * opacity).ToPremultiplied();
                DrawingColor result = Lerp(dst, Blend(src, dst, frame.Description.BlendMode), clipCoverage);
                SoftwarePixelCodec.Write(result.ToStraight(), dstPixel, destination.PixelFormat, destination.AlphaMode);
            }
        }

        frame.Parent.MarkDirty(compositeBounds);
    }

    private void ApplyEffect(SoftwareDrawingImage image, DrawingImageEffect? effect)
    {
        if (effect is null)
        {
            return;
        }

        int count = image.Width * image.Height, bpp = SoftwareDrawingImage.BytesPerPixel(image.PixelFormat);
        byte[] scratch = _device?.Rent(checked(count * 4)) ?? new byte[checked(count * 4)];
        Span<byte> data = image.Buffer.Span;
        if (effect.Kind == DrawingImageEffectKind.ColorMatrix)
        {
            for (int y = 0; y < image.Height; y++)
            {
                for (int x = 0; x < image.Width; x++)
                {
                    int offset = y * image.RowStrideBytes + x * bpp;
                    DrawingColor c = SoftwarePixelCodec.Read(data.Slice(offset, bpp), image.PixelFormat, image.AlphaMode);
                    DrawingColorMatrix m = effect.Matrix;
                    DrawingColor transformed = new(
                        c.R * m.M11 + c.G * m.M21 + c.B * m.M31 + c.A * m.M41 + m.M51,
                        c.R * m.M12 + c.G * m.M22 + c.B * m.M32 + c.A * m.M42 + m.M52,
                        c.R * m.M13 + c.G * m.M23 + c.B * m.M33 + c.A * m.M43 + m.M53,
                        c.R * m.M14 + c.G * m.M24 + c.B * m.M34 + c.A * m.M44 + m.M54);
                    SoftwarePixelCodec.Write(transformed, data.Slice(offset, bpp), image.PixelFormat, image.AlphaMode);
                }
            }
        }
        else if (effect.Kind == DrawingImageEffectKind.GaussianBlur)
        {
            BlurPixels(image, data, data, scratch, effect.Radius, image.AlphaMode);
        }
        else if (effect.Kind is DrawingImageEffectKind.AlphaMask or DrawingImageEffectKind.LuminanceMask && effect.Mask is SoftwareDrawingImage alphaMaskImage)
        {
            for (int y = 0; y < image.Height; y++)
            {
                for (int x = 0; x < image.Width; x++)
                {
                    int off = y * image.RowStrideBytes + x * bpp;
                    DrawingColor c = SoftwarePixelCodec.Read(data.Slice(off, bpp), image.PixelFormat, image.AlphaMode), m = ReadClamped(alphaMaskImage, x, y);
                    float amount = effect.Kind == DrawingImageEffectKind.AlphaMask ? m.A : .2126f * m.R + .7152f * m.G + .0722f * m.B;
                    SoftwarePixelCodec.Write(new DrawingColor(c.R, c.G, c.B, c.A * amount), data.Slice(off, bpp), image.PixelFormat, image.AlphaMode);
                }
            }
        }
        else if (effect.Kind == DrawingImageEffectKind.DropShadow)
        {
            byte[] blurred = _device?.Rent(checked(count * 4)) ?? new byte[checked(count * 4)];
            BlurPixels(image, data, blurred, scratch, effect.Radius, DrawingAlphaMode.Premultiplied);
            int ox = (int)effect.Offset.X, oy = (int)effect.Offset.Y;
            for (int y = 0; y < image.Height; y++)
            {
                for (int x = 0; x < image.Width; x++)
                {
                    int sx = Math.Clamp(x - ox, 0, image.Width - 1), sy = Math.Clamp(y - oy, 0, image.Height - 1);
                    DrawingColor shadowMask = SoftwarePixelCodec.Read(blurred.AsSpan(sy * image.RowStrideBytes + sx * bpp, bpp), image.PixelFormat, DrawingAlphaMode.Premultiplied);
                    int off = y * image.RowStrideBytes + x * bpp;
                    DrawingColor original = SoftwarePixelCodec.Read(data.Slice(off, bpp), image.PixelFormat, image.AlphaMode);
                    DrawingColor shadow = new(effect.Color.R, effect.Color.G, effect.Color.B, effect.Color.A * shadowMask.A);
                    SoftwarePixelCodec.Write(Blend(original.ToPremultiplied(), shadow.ToPremultiplied(), DrawingBlendMode.SourceOver).ToStraight(), data.Slice(off, bpp), image.PixelFormat, image.AlphaMode);
                }
            }

            _device?.Return(blurred);
        }
        _device?.Return(scratch);
    }

    private static void BlurPixels(SoftwareDrawingImage image, ReadOnlySpan<byte> source, Span<byte> destination, Span<byte> horizontal, float radiusValue, DrawingAlphaMode destinationAlphaMode)
    {
        int radius = Math.Clamp((int)MathF.Ceiling(radiusValue), 0, 32);
        int bpp = SoftwareDrawingImage.BytesPerPixel(image.PixelFormat);
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                float r = 0, g = 0, b = 0, a = 0, total = 0;
                for (int k = -radius; k <= radius; k++)
                {
                    int sampleX = Math.Clamp(x + k, 0, image.Width - 1);
                    float weight = radius == 0 ? 1 : MathF.Exp(-(k * k) / (2 * MathF.Max(1, radius * radius / 4f)));
                    int offset = y * image.RowStrideBytes + sampleX * bpp;
                    DrawingColor sample = SoftwarePixelCodec.Read(source.Slice(offset, bpp), image.PixelFormat, image.AlphaMode).ToPremultiplied();
                    r += sample.R * weight;
                    g += sample.G * weight;
                    b += sample.B * weight;
                    a += sample.A * weight;
                    total += weight;
                }
                int outputOffset = y * image.RowStrideBytes + x * bpp;
                SoftwarePixelCodec.Write(new DrawingColor(r / total, g / total, b / total, a / total).ToStraight(), horizontal.Slice(outputOffset, bpp), image.PixelFormat, DrawingAlphaMode.Premultiplied);
            }
        }

        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                float r = 0, g = 0, b = 0, a = 0, total = 0;
                for (int k = -radius; k <= radius; k++)
                {
                    int sampleY = Math.Clamp(y + k, 0, image.Height - 1);
                    float weight = radius == 0 ? 1 : MathF.Exp(-(k * k) / (2 * MathF.Max(1, radius * radius / 4f)));
                    int offset = sampleY * image.RowStrideBytes + x * bpp;
                    DrawingColor sample = SoftwarePixelCodec.Read(horizontal.Slice(offset, bpp), image.PixelFormat, DrawingAlphaMode.Premultiplied).ToPremultiplied();
                    r += sample.R * weight;
                    g += sample.G * weight;
                    b += sample.B * weight;
                    a += sample.A * weight;
                    total += weight;
                }
                int outputOffset = y * image.RowStrideBytes + x * bpp;
                SoftwarePixelCodec.Write(new DrawingColor(r / total, g / total, b / total, a / total).ToStraight(), destination.Slice(outputOffset, bpp), image.PixelFormat, destinationAlphaMode);
            }
        }
    }

    private static DrawingColor Blend(DrawingColor s, DrawingColor d, DrawingBlendMode mode)
    {
        float sa = s.A, da = d.A;
        return mode switch
        {
            DrawingBlendMode.Source => s,
            DrawingBlendMode.Clear => DrawingColor.Transparent,
            DrawingBlendMode.DestinationOver => new(d.R + s.R * (1 - da), d.G + s.G * (1 - da), d.B + s.B * (1 - da), da + sa * (1 - da)),
            DrawingBlendMode.SourceIn => new(s.R * da, s.G * da, s.B * da, sa * da),
            DrawingBlendMode.SourceOut => new(s.R * (1 - da), s.G * (1 - da), s.B * (1 - da), sa * (1 - da)),
            DrawingBlendMode.DestinationIn => new(d.R * sa, d.G * sa, d.B * sa, da * sa),
            DrawingBlendMode.DestinationOut => new(d.R * (1 - sa), d.G * (1 - sa), d.B * (1 - sa), da * (1 - sa)),
            DrawingBlendMode.Additive => new(MathF.Min(1, s.R + d.R), MathF.Min(1, s.G + d.G), MathF.Min(1, s.B + d.B), MathF.Min(1, sa + da)),
            DrawingBlendMode.Multiply => Artistic(s, d, sa * da, (a, b) => a * b),
            DrawingBlendMode.Screen => Artistic(s, d, sa * da, (a, b) => a + b - a * b),
            _ => new(s.R + d.R * (1 - sa), s.G + d.G * (1 - sa), s.B + d.B * (1 - sa), sa + da * (1 - sa))
        };
    }

    private static DrawingColor Artistic(DrawingColor s, DrawingColor d, float overlap, Func<float, float, float> blend)
    {
        float sa = s.A, da = d.A;
        return new(
            s.R * (1 - da) + d.R * (1 - sa) + overlap * blend(sa == 0 ? 0 : s.R / sa, da == 0 ? 0 : d.R / da),
            s.G * (1 - da) + d.G * (1 - sa) + overlap * blend(sa == 0 ? 0 : s.G / sa, da == 0 ? 0 : d.G / da),
            s.B * (1 - da) + d.B * (1 - sa) + overlap * blend(sa == 0 ? 0 : s.B / sa, da == 0 ? 0 : d.B / da),
            sa + da - overlap);
    }

    private static float Extend(float t, DrawingExtendMode mode)
    {
        if (mode == DrawingExtendMode.Repeat)
        {
            return t - MathF.Floor(t);
        }

        if (mode == DrawingExtendMode.Mirror)
        {
            float v = t - 2 * MathF.Floor(t / 2);
            return v <= 1 ? v : 2 - v;
        }
        return Math.Clamp(t, 0, 1);
    }
    private static DrawingColor Lerp(DrawingColor a, DrawingColor b, float t) =>
        new(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t, a.A + (b.A - a.A) * t);
    private static bool ContainsRect(Vector2 p, DrawingRect r) => p.X >= r.X && p.X < r.X + r.Width && p.Y >= r.Y && p.Y < r.Y + r.Height;
    private static bool ContainsPath(DrawingContour[] contours, Vector2 point, DrawingFillRule fillRule)
    {
        int winding = 0, crossings = 0;
        foreach (DrawingContour contour in contours)
        {
            ReadOnlySpan<Vector2> points = contour.Span;
            if (points.Length < 3)
            {
                continue;
            }

            int count = points.Length;
            for (int i = 0; i < count; i++)
            {
                Vector2 a = points[i], b = points[(i + 1) % points.Length];
                if ((a.Y > point.Y) != (b.Y > point.Y))
                {
                    float intersection = (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y) + a.X;
                    if (intersection > point.X)
                    {
                        crossings++;
                        winding += b.Y > a.Y ? 1 : -1;
                    }
                }
            }
        }
        return fillRule == DrawingFillRule.EvenOdd ? (crossings & 1) != 0 : winding != 0;
    }
    private static DrawingRect TransformBounds(DrawingRect rect, Matrix3x2 transform)
    {
        Vector2 a = Vector2.Transform(new(rect.X, rect.Y), transform), b = Vector2.Transform(new(rect.X + rect.Width, rect.Y), transform);
        Vector2 c = Vector2.Transform(new(rect.X + rect.Width, rect.Y + rect.Height), transform), d = Vector2.Transform(new(rect.X, rect.Y + rect.Height), transform);
        float minX = MathF.Min(MathF.Min(a.X, b.X), MathF.Min(c.X, d.X)), minY = MathF.Min(MathF.Min(a.Y, b.Y), MathF.Min(c.Y, d.Y));
        float maxX = MathF.Max(MathF.Max(a.X, b.X), MathF.Max(c.X, d.X)), maxY = MathF.Max(MathF.Max(a.Y, b.Y), MathF.Max(c.Y, d.Y));
        return new(minX, minY, maxX - minX, maxY - minY);
    }
    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _target.ThrowIfDisposed();
    }

    private struct CanvasState
    {
        public Matrix3x2 Transform = Matrix3x2.Identity;
        public float Opacity = 1;
        public DrawingBlendMode BlendMode = DrawingBlendMode.SourceOver;
        public DrawingAntialiasMode AntialiasMode = DrawingAntialiasMode.PerPrimitive;
        public DrawingSamplingMode SamplingMode = DrawingSamplingMode.Linear;
        public byte[]? Clip;
        public CanvasState() { }
        public readonly CanvasState Clone() => this;
    }
    private readonly record struct LayerFrame(SoftwareDrawingTarget Parent, CanvasState ParentState, DrawingLayerDesc Description, SoftwareDrawingTarget Target, byte[] PooledBuffer);

    private static DrawingColor LerpPremultiplied(DrawingColor a, DrawingColor b, float t) =>
        Lerp(a.ToPremultiplied(), b.ToPremultiplied(), t).ToStraight();
}
