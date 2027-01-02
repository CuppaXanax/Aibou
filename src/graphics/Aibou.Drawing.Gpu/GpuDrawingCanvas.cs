using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Core.Math;
using Aibou.RHI;

namespace Aibou.Drawing.Gpu;

/// <summary>Records and submits batched drawing operations to an RHI command list.</summary>
[SuppressMessage("Reliability", "CA2213", Justification = "A canvas borrows its target and must not dispose caller-owned targets.")]
public sealed class GpuDrawingCanvas : IDrawingCanvas
{
    private const int InitialGlyphPinCapacity = 64;
    private readonly GpuDrawingDevice _device;
    private IRHICommandList _commands;
    private readonly bool _ownsCommandList;
    private readonly DrawingQuadVertex[] _vertices;
    private readonly uint[] _indices;
    private readonly List<Vector2> _meshVertices = new(256);
    private readonly List<int> _meshIndices = new(384);
    private readonly Stack<CanvasState> _states = new();
    private readonly Stack<LayerFrame> _layers = new();
    private readonly List<GpuDrawingTarget> _layerTargets = [];
    private readonly DrawingPathBuilder _glyphPathBuilder = new();
    private GpuGlyphAtlas.Entry[]? _glyphPins;
    private int _glyphPinCount;
    private GpuDrawingTarget _target;
    private RHIBufferHandle _vertexBuffer;
    private RHIBufferHandle _indexBuffer;
    private Matrix3x2 _transform = Matrix3x2.Identity;
    private float _opacity = 1;
    private DrawingBlendMode _blendMode = DrawingBlendMode.SourceOver;
    private DrawingAntialiasMode _antialiasMode = DrawingAntialiasMode.PerPrimitive;
    private DrawingSamplingMode _samplingMode = DrawingSamplingMode.Linear;
    private DrawingRect _clip;
    private Vector2 _blurStep;
    private bool _hasClip;
    private int _vertexCount;
    private int _indexCount;
    private int _uploadedVertexCount;
    private int _uploadedIndexCount;
    private int _brushKind;
    private RHITextureHandle _boundTexture;
    private DrawingBrush? _activeBrush;
    private bool _disposed;

    internal GpuDrawingCanvas(GpuDrawingDevice device, GpuDrawingTarget target, IRHICommandList commands, bool ownsCommandList)
    {
        _device = device;
        _target = target;
        _commands = commands;
        _ownsCommandList = ownsCommandList;
        (_vertices, _indices, _vertexBuffer, _indexBuffer) = device.AcquireUploadBuffers();
        BindTarget(target);
    }

    // Only the device's private replay canvas is reused, never a caller-visible BeginDraw result.
    internal void RestartReplay(GpuDrawingTarget target)
    {
        _target = target;
        _commands = _device.Device.AcquireCommandList(RHIQueueType.Graphics);
        (_, _, _vertexBuffer, _indexBuffer) = _device.AcquireUploadBuffers();
        _uploadedVertexCount = _uploadedIndexCount = 0;
        _states.Clear();
        _layerTargets.Clear();
        _transform = Matrix3x2.Identity;
        _opacity = 1;
        _blendMode = DrawingBlendMode.SourceOver;
        _antialiasMode = DrawingAntialiasMode.PerPrimitive;
        _samplingMode = DrawingSamplingMode.Linear;
        _clip = default;
        _hasClip = false;
        _brushKind = 0;
        _boundTexture = default;
        _activeBrush = null;
        _disposed = false;
        BindTarget(target);
    }

    /// <inheritdoc />
    public float Opacity
    {
        get => _opacity;
        set
        {
            ThrowIfDisposed();
            float opacity = Math.Clamp(value, 0, 1);
            if (_opacity == opacity)
            {
                return;
            }

            Flush();
            _opacity = opacity;
        }
    }

    /// <inheritdoc />
    public DrawingBlendMode BlendMode
    {
        get => _blendMode;
        set
        {
            ThrowIfDisposed();
            if (_blendMode == value)
            {
                return;
            }

            Flush();
            _blendMode = value;
        }
    }

    /// <inheritdoc />
    public DrawingAntialiasMode AntialiasMode
    {
        get => _antialiasMode;
        set => _antialiasMode = value;
    }

    /// <inheritdoc />
    public DrawingSamplingMode SamplingMode
    {
        get => _samplingMode;
        set => _samplingMode = value;
    }

    /// <inheritdoc />
    public void Save()
    {
        ThrowIfDisposed();
        _states.Push(new CanvasState(_transform, _opacity, _blendMode, _antialiasMode, _samplingMode, _clip, _hasClip));
    }

    /// <inheritdoc />
    public void Restore()
    {
        ThrowIfDisposed();
        if (_states.Count == 0)
        {
            throw new InvalidOperationException("There is no saved drawing state.");
        }

        Flush();
        CanvasState state = _states.Pop();
        _transform = state.Transform;
        _opacity = state.Opacity;
        _blendMode = state.BlendMode;
        _antialiasMode = state.AntialiasMode;
        _samplingMode = state.SamplingMode;
        _clip = state.Clip;
        _hasClip = state.HasClip;
        ApplyScissor();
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
        _transform = transform;
    }
    /// <inheritdoc />
    public void Transform(Matrix3x2 transform)
    {
        ThrowIfDisposed();
        _transform *= transform;
    }

    /// <inheritdoc />
    public void ClipRect(DrawingRect rect)
    {
        ThrowIfDisposed();
        Flush();
        DrawingRect transformed = TransformBounds(rect, _transform);
        _clip = _hasClip ? Intersect(_clip, transformed) : transformed;
        _hasClip = true;
        ApplyScissor();
    }

    /// <inheritdoc />
    public void ClipPath(DrawingPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        ClipRect(path.Bounds);
    }

    /// <inheritdoc />
    public void PushLayer(in DrawingLayerDesc description)
    {
        ThrowIfDisposed();
        Flush();
        GpuDrawingTarget parent = _target;
        GpuDrawingTarget layer = (GpuDrawingTarget)_device.CreateTarget(parent.Width, parent.Height, parent.PixelFormat, parent.AlphaMode);
        _layerTargets.Add(layer);
        _layers.Push(new LayerFrame(parent, description, _transform, _opacity, _blendMode, _clip, _hasClip));
        _target = layer;
        _opacity = 1;
        _blendMode = DrawingBlendMode.SourceOver;
        _clip = default;
        _hasClip = false;
        BindTarget(layer);
        _commands.ClearRenderTarget(layer.TextureHandle, new Color4(0, 0, 0, 0));
    }

    /// <inheritdoc />
    public void PopLayer()
    {
        ThrowIfDisposed();
        if (_layers.Count == 0)
        {
            throw new InvalidOperationException("There is no open drawing layer.");
        }

        Flush();
        GpuDrawingTarget layer = _target;
        LayerFrame frame = _layers.Pop();
        TransitionTarget(layer, RHIResourceState.ShaderResource);

        _transform = Matrix3x2.Identity;
        if (frame.Description.Effect is { Kind: DrawingImageEffectKind.GaussianBlur, Radius: > 0 } blur)
        {
            GpuDrawingTarget horizontal = (GpuDrawingTarget)_device.CreateTarget(layer.Width, layer.Height,
                layer.PixelFormat, layer.AlphaMode);
            _layerTargets.Add(horizontal);
            _target = horizontal;
            _hasClip = false;
            _opacity = 1;
            _blendMode = DrawingBlendMode.Source;
            BindTarget(horizontal);
            _blurStep = new(blur.Radius / (2 * layer.Width), 0);
            var bounds = new DrawingRect(0, 0, layer.Width, layer.Height);
            DrawImage(layer, bounds, bounds);
            TransitionTarget(horizontal, RHIResourceState.ShaderResource);
            layer = horizontal;
            _blurStep = new(0, blur.Radius / (2 * layer.Height));
        }
        _target = frame.Parent;
        _opacity = frame.Opacity;
        _clip = frame.Clip;
        _hasClip = frame.HasClip;
        BindTarget(_target);
        _blendMode = frame.Description.BlendMode;
        DrawImage(layer, new DrawingRect(0, 0, layer.Width, layer.Height),
            new DrawingRect(0, 0, _target.Width, _target.Height), frame.Description.Opacity);
        _blurStep = default;
        _transform = frame.Transform;
        _blendMode = frame.BlendMode;
    }

    /// <inheritdoc />
    public void Clear(DrawingColor color)
    {
        ThrowIfDisposed();
        EndGlyphAtlasBatch();
        Flush();
        DrawingColor premultiplied = color.ToPremultiplied();
        _commands.ClearRenderTarget(_target.TextureHandle, new Color4(premultiplied.R, premultiplied.G, premultiplied.B, premultiplied.A));
    }

    /// <inheritdoc />
    public void FillRect(DrawingRect rect, DrawingBrush brush)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(brush);
        if (rect.IsEmpty)
        {
            return;
        }

        if (brush.ImageSource is not null)
        {
            if (brush.Transform == Matrix3x2.Identity && brush.ExtendMode == DrawingExtendMode.Clamp)
            {
                DrawImage(brush.ImageSource, new DrawingRect(0, 0, brush.ImageSource.Width, brush.ImageSource.Height), rect, brush.Opacity);
            }
            else
            {
                FillMeshWithBrush(DrawingPath.CreateRect(rect), brush, null);
            }
            return;
        }
        AddQuad(rect, brush);
    }

    /// <inheritdoc />
    public void StrokeRect(DrawingRect rect, DrawingBrush brush, in DrawingStrokeStyle style)
    {
        ArgumentNullException.ThrowIfNull(brush);
        FillStrokePath(DrawingPath.CreateRect(rect), brush, style);
    }

    /// <inheritdoc />
    public void FillRoundedRect(DrawingRoundedRect rect, DrawingBrush brush) =>
        FillPath(DrawingPath.CreateRoundedRect(rect), brush);

    /// <inheritdoc />
    public void StrokeRoundedRect(DrawingRoundedRect rect, DrawingBrush brush, in DrawingStrokeStyle style) =>
        StrokePath(DrawingPath.CreateRoundedRect(rect), brush, style);

    /// <inheritdoc />
    public void FillEllipse(DrawingEllipse ellipse, DrawingBrush brush) =>
        FillPath(DrawingPath.CreateEllipse(ellipse), brush);

    /// <inheritdoc />
    public void StrokeEllipse(DrawingEllipse ellipse, DrawingBrush brush, in DrawingStrokeStyle style) =>
        StrokePath(DrawingPath.CreateEllipse(ellipse), brush, style);

    /// <inheritdoc />
    public void DrawLine(Vector2 start, Vector2 end, DrawingBrush brush, in DrawingStrokeStyle style) =>
        StrokePath(DrawingPath.CreatePolyline([start, end]), brush, style);

    /// <inheritdoc />
    public void FillPath(DrawingPath path, DrawingBrush brush)
        => FillPath(path, brush, null);

    /// <inheritdoc />
    public void FillPath(DrawingPath path, DrawingBrush brush, DrawingMesh2D? preTessellatedMesh)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(brush);
        if (brush.Kind == DrawingBrushKind.Image)
        {
            FillMeshWithBrush(path, brush, preTessellatedMesh);
            return;
        }
        if (preTessellatedMesh is not null)
        {
            if (brush.Kind is DrawingBrushKind.LinearGradient or DrawingBrushKind.RadialGradient)
            {
                DrawGradientMesh(preTessellatedMesh.Vertices, preTessellatedMesh.Indices, brush);
            }
            else
            {
                AddMesh(preTessellatedMesh.Vertices, preTessellatedMesh.Indices, brush);
            }

            return;
        }
        _meshVertices.Clear();
        _meshIndices.Clear();
        DrawingPathTessellator.TessellateFill(path, _meshVertices, _meshIndices);
        if (brush.Kind is DrawingBrushKind.LinearGradient or DrawingBrushKind.RadialGradient)
        {
            DrawGradientMesh(_meshVertices, _meshIndices, brush);
            return;
        }
        AddMesh(_meshVertices, _meshIndices, brush);
    }

    /// <inheritdoc />
    public void StrokePath(DrawingPath path, DrawingBrush brush, in DrawingStrokeStyle style)
        => StrokePath(path, brush, style, null);

    /// <inheritdoc />
    public void StrokePath(DrawingPath path, DrawingBrush brush, in DrawingStrokeStyle style, DrawingMesh2D? preTessellatedMesh)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(brush);
        DrawingStrokeStyle stroke = style;
        FillStrokePath(path, brush, stroke, preTessellatedMesh);
    }

    /// <inheritdoc />
    public void DrawImage(IDrawingImage image, DrawingRect source, DrawingRect destination, float opacity = 1)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(image);
        if (source.IsEmpty || destination.IsEmpty || opacity <= 0)
        {
            return;
        }

        RHITextureHandle texture = GetTexture(image);
        EndGlyphAtlasBatch();
        Flush();
        TransitionImageToShaderResource(image);
        _brushKind = _blurStep != default ? 6 : image.PixelFormat == DrawingPixelFormat.A8Unorm ? 4 : 3;
        _boundTexture = texture;
        _activeBrush = null;

        float u0 = source.X / image.Width;
        float v0 = source.Y / image.Height;
        float u1 = (source.X + source.Width) / image.Width;
        float v1 = (source.Y + source.Height) / image.Height;
        float alpha = Math.Clamp(opacity, 0, 1);
        DrawingColor tint = new(1, 1, 1, alpha);
        Vector2 p0 = new(destination.X, destination.Y);
        Vector2 p1 = new(destination.X + destination.Width, destination.Y);
        Vector2 p2 = new(destination.X + destination.Width, destination.Y + destination.Height);
        Vector2 p3 = new(destination.X, destination.Y + destination.Height);
        AddRawQuad(p0, p1, p2, p3, new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u1, v1), new Vector2(u0, v1), tint);
        Flush();
        _boundTexture = default;
        _brushKind = 0;
    }

    /// <inheritdoc />
    public void DrawGlyphRun(DrawingGlyphRun glyphRun, Vector2 origin, DrawingBrush brush)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(glyphRun);
        ArgumentNullException.ThrowIfNull(brush);
        if (!float.IsFinite(glyphRun.FontSize) || glyphRun.FontSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(glyphRun), "The font size must be finite and positive.");
        }

        DrawingFontVariations variations = glyphRun.Variations;
        // Atlas shaders use the texture slot for glyph data, not image or gradient paint.
        if (!_ownsCommandList || brush.Kind != DrawingBrushKind.Solid)
        {
            foreach (DrawingPositionedGlyph glyph in glyphRun.Glyphs.Span)
            {
                DrawGlyphOutlineFallback(glyphRun.FontFace, glyph, glyphRun.FontSize, variations, origin, brush,
                    glyph.Metrics.Bounds);
            }

            return;
        }

        int sizeBucket = Math.Max(1, checked((int)MathF.Round(glyphRun.FontSize * 64)));
        Func<IDrawingFontFace, uint, DrawingFontVariations, DrawingGlyphRaster?>? msdfGenerator =
            _device.MsdfGenerator;
        int msdfGeneratorVersion = _device.MsdfGeneratorVersion;

        foreach (DrawingPositionedGlyph positioned in glyphRun.Glyphs.Span)
        {
            IDrawingFontFace face = glyphRun.FontFace;
            DrawingPositionedGlyph glyph = positioned;
            if (face is DrawingFontFallbackChain chain &&
                chain.TryResolveGlyph(positioned.GlyphId, out IDrawingFontFace? child, out uint childId))
            {
                face = child;
                glyph = new DrawingPositionedGlyph(childId, positioned.Position, positioned.Metrics);
            }

            IDrawingRasterFontFace? rasterFace = face as IDrawingRasterFontFace;
            DrawingFontRasterCapabilities capabilities = rasterFace?.RasterCapabilities ?? DrawingFontRasterCapabilities.None;
            bool supportsColor = (capabilities & DrawingFontRasterCapabilities.PremultipliedColor) != 0 &&
                (face is not IDrawingColorGlyphFontFace colorFace || colorFace.IsColorGlyph(glyph.GlyphId));
            bool supportsCoverage = (capabilities & DrawingFontRasterCapabilities.GrayscaleCoverage) != 0;
            DrawingFontHintingMode hinting = (capabilities & DrawingFontRasterCapabilities.Hinting) != 0
                ? DrawingFontHintingMode.Normal : DrawingFontHintingMode.None;
            DrawingRect glyphBounds = glyph.Metrics.Bounds;
            if (glyphBounds.IsEmpty &&
                _device.GlyphCache.TryGetCachedOutline(face, glyph.GlyphId, glyphRun.FontSize,
                    new DrawingGlyphCacheVariant(variations: variations), out DrawingPath? cachedOutline) &&
                IsEmptyOutline(cachedOutline) &&
                (!supportsColor || HasCachedRasterFailure(rasterFace!, glyph.GlyphId, variations,
                    GpuGlyphAtlasKind.Color, sizeBucket, hinting)) &&
                (msdfGenerator is null || HasCachedRasterFailure(face, glyph.GlyphId, variations,
                    GpuGlyphAtlasKind.Msdf, 0, DrawingFontHintingMode.None, msdfGeneratorVersion)) &&
                (!supportsCoverage || HasCachedRasterFailure(rasterFace!, glyph.GlyphId, variations,
                    GpuGlyphAtlasKind.Coverage, sizeBucket, hinting)))
            {
                continue;
            }

            GpuGlyphAtlas.Entry? colorEntry = null;
            bool gotColor = supportsColor && TryGetAtlasEntry(rasterFace!, glyph.GlyphId, variations,
                    GpuGlyphAtlasKind.Color, sizeBucket, hinting, out colorEntry);
            if (gotColor)
            {
                QueueAtlasGlyph(colorEntry!, glyph, origin, brush, 1);
                continue;
            }

            if (msdfGenerator is not null)
            {
                if (_device.GlyphAtlas.TryGet(face, glyph.GlyphId, variations, GpuGlyphAtlasKind.Msdf, 0,
                        DrawingFontHintingMode.None, out GpuGlyphAtlas.Entry msdfEntry, msdfGeneratorVersion))
                {
                    QueueAtlasGlyph(msdfEntry, glyph, origin, brush, glyphRun.FontSize / 48f);
                    continue;
                }

                if (!_device.GlyphAtlas.HasRasterFailure(face, glyph.GlyphId, variations, GpuGlyphAtlasKind.Msdf,
                        0, DrawingFontHintingMode.None, msdfGeneratorVersion))
                {
                    DrawingGlyphRaster? msdfRaster = msdfGenerator(face, glyph.GlyphId, variations);
                    if (msdfRaster is DrawingGlyphRaster generated)
                    {
                        if (!GpuGlyphAtlas.IsValidRaster(GpuGlyphAtlasKind.Msdf, generated))
                        {
                            _device.GlyphAtlas.RememberRasterFailure(face, glyph.GlyphId, variations,
                                GpuGlyphAtlasKind.Msdf, 0, DrawingFontHintingMode.None, msdfGeneratorVersion);
                        }
                        else if (_device.GlyphAtlas.TryStore(face, glyph.GlyphId, variations, GpuGlyphAtlasKind.Msdf, 0,
                                     DrawingFontHintingMode.None, generated, out msdfEntry, msdfGeneratorVersion))
                        {
                            QueueAtlasGlyph(msdfEntry, glyph, origin, brush, glyphRun.FontSize / 48f);
                            continue;
                        }
                    }
                    else
                    {
                        _device.GlyphAtlas.RememberRasterFailure(face, glyph.GlyphId, variations,
                            GpuGlyphAtlasKind.Msdf, 0, DrawingFontHintingMode.None, msdfGeneratorVersion);
                    }
                }
            }

            GpuGlyphAtlas.Entry? coverageEntry = null;
            bool gotCoverage = supportsCoverage && TryGetAtlasEntry(rasterFace!, glyph.GlyphId, variations,
                GpuGlyphAtlasKind.Coverage, sizeBucket, hinting,
                out coverageEntry);
            if (gotCoverage)
            {
                QueueAtlasGlyph(coverageEntry!, glyph, origin, brush, 1);
                continue;
            }

            DrawGlyphOutlineFallback(face, glyph, glyphRun.FontSize, variations, origin, brush,
                glyphBounds);
        }
    }

    private void DrawGlyphOutlineFallback(
        IDrawingFontFace face,
        DrawingPositionedGlyph glyph,
        float fontSize,
        DrawingFontVariations variations,
        Vector2 origin,
        DrawingBrush brush,
        DrawingRect glyphBounds)
    {
        DrawingGlyphCacheVariant outlineVariant = new(variations: variations);
        DrawingGlyphCache glyphCache = _device.GlyphCache;
        DrawingPath? outline;
        if (!glyphCache.TryGetCachedOutline(face, glyph.GlyphId, fontSize, outlineVariant, out outline))
        {
            outline = glyphCache.GetOrCreateOutline(face, glyph.GlyphId, fontSize, outlineVariant,
                quantizedFontSize =>
                {
                    _glyphPathBuilder.Reset();
                    bool hasOutline = face is IDrawingVariableFontFace variableFace
                        ? variableFace.TryGetGlyphOutline(glyph.GlyphId, quantizedFontSize, variations, _glyphPathBuilder)
                        : face.TryGetGlyphOutline(glyph.GlyphId, quantizedFontSize, _glyphPathBuilder);
                    return hasOutline ? _glyphPathBuilder.Build() : null;
                });
        }
        if (glyphBounds.IsEmpty && IsEmptyOutline(outline))
        {
            return;
        }

        if (outline is not null)
        {
            EndGlyphAtlasBatch();
            DrawingMesh2D? mesh = _device.GlyphCache.GetOrCreateMesh(face, glyph.GlyphId, fontSize,
                outlineVariant, () => DrawingPathTessellator.TessellateFill(outline));
            Matrix3x2 translation = Matrix3x2.CreateTranslation(origin + glyph.Position);
            FillPath(outline.Transform(translation), brush, mesh?.Transform(translation));
        }
        else
        {
            EndGlyphAtlasBatch();
            FillRect(new DrawingRect(origin.X + glyph.Position.X + glyphBounds.X,
                origin.Y + glyph.Position.Y + glyphBounds.Y, glyphBounds.Width, glyphBounds.Height), brush);
        }
    }

    private static bool IsEmptyOutline(DrawingPath? outline) =>
        outline is null || outline.Verbs.IsEmpty || outline.Bounds.IsEmpty;

    private bool HasCachedRasterFailure(
        IDrawingFontFace face,
        uint glyphId,
        DrawingFontVariations variations,
        GpuGlyphAtlasKind kind,
        int sizeBucket,
        DrawingFontHintingMode hinting,
        int generatorVersion = 0) =>
        !_device.GlyphAtlas.TryGet(face, glyphId, variations, kind, sizeBucket, hinting,
            out GpuGlyphAtlas.Entry _, generatorVersion) &&
        _device.GlyphAtlas.HasRasterFailure(face, glyphId, variations, kind, sizeBucket, hinting, generatorVersion);

    private bool TryGetAtlasEntry(
        IDrawingRasterFontFace rasterFace,
        uint glyphId,
        DrawingFontVariations variations,
        GpuGlyphAtlasKind kind,
        int sizeBucket,
        DrawingFontHintingMode hinting,
        out GpuGlyphAtlas.Entry? entry)
    {
        if (_device.GlyphAtlas.TryGet(rasterFace, glyphId, variations, kind, sizeBucket, hinting, out GpuGlyphAtlas.Entry cached))
        {
            entry = cached;
            return true;
        }
        if (_device.GlyphAtlas.HasRasterFailure(rasterFace, glyphId, variations, kind, sizeBucket, hinting))
        {
            entry = null;
            return false;
        }

        DrawingGlyphCacheVariant variant = kind == GpuGlyphAtlasKind.Color
            ? new DrawingGlyphCacheVariant(hinting, DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Premultiplied,
                variations: variations)
            : new DrawingGlyphCacheVariant(hinting, DrawingPixelFormat.A8Unorm, DrawingAlphaMode.Premultiplied,
                variations: variations);
        if (!rasterFace.TryRasterizeGlyph(glyphId, sizeBucket / 64f, variant, out DrawingGlyphRaster raster) ||
            raster.Info.Width == 0 || raster.Info.Height == 0)
        {
            _device.GlyphAtlas.RememberRasterFailure(rasterFace, glyphId, variations, kind, sizeBucket, hinting);
            entry = null;
            return false;
        }
        if (!_device.GlyphAtlas.TryStore(rasterFace, glyphId, variations, kind, sizeBucket, hinting, raster, out cached))
        {
            entry = null;
            return false;
        }

        entry = cached;
        return true;
    }

    private void QueueAtlasGlyph(GpuGlyphAtlas.Entry entry, DrawingPositionedGlyph glyph, Vector2 origin,
        DrawingBrush brush, float scale)
    {
        if (_glyphPins is null)
        {
            _glyphPins = GpuGlyphAtlas.RentPinBuffer(InitialGlyphPinCapacity);
        }
        bool alreadyPinned = false;
        for (int i = 0; i < _glyphPinCount; i++)
        {
            if (ReferenceEquals(_glyphPins[i], entry))
            {
                alreadyPinned = true;
                break;
            }
        }
        if (!alreadyPinned)
        {
            if (_glyphPinCount == _glyphPins.Length)
            {
                _glyphPins = GpuGlyphAtlas.GrowPinBuffer(_glyphPins, _glyphPinCount,
                    Math.Min(GpuGlyphAtlas.MaximumEntries, _glyphPins.Length * 2));
            }
            _glyphPins[_glyphPinCount++] = entry;
            entry.PinCount++;
        }

        int kind = entry.Kind switch
        {
            GpuGlyphAtlasKind.Coverage => 4,
            GpuGlyphAtlasKind.Color => 3,
            _ => 5
        };
        if (_indexCount > 0 && (_brushKind != kind || _boundTexture != entry.Texture))
        {
            Flush();
        }
        _brushKind = kind;
        _boundTexture = entry.Texture;
        _activeBrush = null;

        float left = origin.X + glyph.Position.X + entry.RasterInfo.Origin.X * scale;
        float top = origin.Y + glyph.Position.Y + entry.RasterInfo.Origin.Y * scale;
        float right = left + entry.Width * scale;
        float bottom = top + entry.Height * scale;
        float u0 = entry.X / (float)GpuGlyphAtlas.Width;
        float v0 = entry.Y / (float)GpuGlyphAtlas.Height;
        float u1 = (entry.X + entry.Width) / (float)GpuGlyphAtlas.Width;
        float v1 = (entry.Y + entry.Height) / (float)GpuGlyphAtlas.Height;
        AddGlyphQuad(new Vector2(left, top), new Vector2(right, top), new Vector2(right, bottom),
            new Vector2(left, bottom), new Vector2(u0, v0), new Vector2(u1, v0),
            new Vector2(u1, v1), new Vector2(u0, v1), brush, entry.Kind);
    }

    private void AddGlyphQuad(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3,
        Vector2 uv0, Vector2 uv1, Vector2 uv2, Vector2 uv3, DrawingBrush brush, GpuGlyphAtlasKind kind)
    {
        EnsureCapacity(4, 6);
        DrawingColor color0;
        DrawingColor color1;
        DrawingColor color2;
        DrawingColor color3;
        if (kind == GpuGlyphAtlasKind.Color)
        {
            float alpha = Math.Clamp(brush.Opacity * _opacity, 0, 1);
            color0 = color1 = color2 = color3 = new DrawingColor(alpha, alpha, alpha, alpha);
        }
        else
        {
            color0 = Premultiply(EvaluatePaint(brush, p0));
            color1 = Premultiply(EvaluatePaint(brush, p1));
            color2 = Premultiply(EvaluatePaint(brush, p2));
            color3 = Premultiply(EvaluatePaint(brush, p3));
        }

        int firstVertex = _vertexCount;
        _vertices[_vertexCount++] = CreateVertex(p0, uv0, color0);
        _vertices[_vertexCount++] = CreateVertex(p1, uv1, color1);
        _vertices[_vertexCount++] = CreateVertex(p2, uv2, color2);
        _vertices[_vertexCount++] = CreateVertex(p3, uv3, color3);
        _indices[_indexCount++] = (uint)firstVertex;
        _indices[_indexCount++] = (uint)(firstVertex + 1);
        _indices[_indexCount++] = (uint)(firstVertex + 2);
        _indices[_indexCount++] = (uint)firstVertex;
        _indices[_indexCount++] = (uint)(firstVertex + 2);
        _indices[_indexCount++] = (uint)(firstVertex + 3);
    }

    private void EndGlyphAtlasBatch()
    {
        if (_brushKind is 3 or 4 or 5)
        {
            Flush();
            _brushKind = 0;
            _boundTexture = default;
            _activeBrush = null;
        }
    }

    /// <inheritdoc />
    public void DrawDisplayList(DrawingDisplayList displayList)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(displayList);
        if (_device.DisplayListCache is DrawingDisplayListCache cache)
        {
            displayList.Replay(this, cache, Matrix3x2.Identity);
        }
        else
        {
            displayList.Replay(this);
        }
    }

    private void FillStrokePath(DrawingPath path, DrawingBrush brush, in DrawingStrokeStyle style, DrawingMesh2D? cachedMesh = null)
    {
        DrawingStrokeStyle stroke = style;
        DrawingMesh2D mesh = cachedMesh ?? DrawingPathTessellator.TessellateStroke(path, stroke);
        if (brush.Kind == DrawingBrushKind.Image)
        {
            FillMeshWithBrush(path, brush, mesh);
            return;
        }
        AddMesh(mesh.Vertices, mesh.Indices, brush);
    }

    private void FillMeshWithBrush(DrawingPath path, DrawingBrush brush, DrawingMesh2D? cachedMesh)
    {
        EndGlyphAtlasBatch();
        IReadOnlyList<Vector2> vertices;
        IReadOnlyList<int> indices;
        if (cachedMesh is not null)
        {
            vertices = cachedMesh.Vertices;
            indices = cachedMesh.Indices;
        }
        else
        {
            _meshVertices.Clear();
            _meshIndices.Clear();
            DrawingPathTessellator.TessellateFill(path, _meshVertices, _meshIndices);
            vertices = _meshVertices;
            indices = _meshIndices;
        }
        DrawingRect bounds = path.Bounds;
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        IDrawingImage image = brush.ImageSource!;
        RHITextureHandle texture = GetTexture(image);
        Flush();
        TransitionImageToShaderResource(image);
        _brushKind = image.PixelFormat == DrawingPixelFormat.A8Unorm ? 4 : 3;
        _boundTexture = texture;
        _activeBrush = brush;
        bool invertible = Matrix3x2.Invert(brush.Transform, out Matrix3x2 inverse);
        for (int i = 0; i < indices.Count; i += 3)
        {
            Vector2 a = vertices[indices[i]];
            Vector2 b = vertices[indices[i + 1]];
            Vector2 c = vertices[indices[i + 2]];
            Vector2 uvA = new((a.X - bounds.X) / bounds.Width, (a.Y - bounds.Y) / bounds.Height);
            Vector2 uvB = new((b.X - bounds.X) / bounds.Width, (b.Y - bounds.Y) / bounds.Height);
            Vector2 uvC = new((c.X - bounds.X) / bounds.Width, (c.Y - bounds.Y) / bounds.Height);
            if (invertible)
            {
                uvA = Vector2.Transform(uvA, inverse);
                uvB = Vector2.Transform(uvB, inverse);
                uvC = Vector2.Transform(uvC, inverse);
            }
            AddTriangle(a, b, c,
                uvA, uvB, uvC, DrawingColor.White, 1);
        }
        Flush();
        _activeBrush = null;
        _boundTexture = default;
        _brushKind = 0;
    }

    private void AddQuad(DrawingRect rect, DrawingBrush brush)
    {
        Vector2 p0 = new(rect.X, rect.Y);
        Vector2 p1 = new(rect.X + rect.Width, rect.Y);
        Vector2 p2 = new(rect.X + rect.Width, rect.Y + rect.Height);
        Vector2 p3 = new(rect.X, rect.Y + rect.Height);
        AddQuad(p0, p1, p2, p3, brush);
    }

    private void AddQuad(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, DrawingBrush brush)
    {
        if (brush.Kind is DrawingBrushKind.LinearGradient or DrawingBrushKind.RadialGradient)
        {
            EndGlyphAtlasBatch();
            Flush();
            BeginGradient(brush);
            AddGradientTriangle(p0, p1, p2);
            AddGradientTriangle(p0, p2, p3);
            Flush();
            EndSpecialBrush();
            return;
        }
        AddTriangle(p0, p1, p2, p0, p1, p2, brush);
        AddTriangle(p0, p2, p3, p0, p2, p3, brush);
    }

    private void DrawGradientMesh(IReadOnlyList<Vector2> vertices, IReadOnlyList<int> indices, DrawingBrush brush)
    {
        EndGlyphAtlasBatch();
        Flush();
        BeginGradient(brush);
        for (int i = 0; i + 2 < indices.Count; i += 3)
        {
            AddGradientTriangle(vertices[indices[i]], vertices[indices[i + 1]], vertices[indices[i + 2]]);
        }

        Flush();
        EndSpecialBrush();
    }

    private void BeginGradient(DrawingBrush brush)
    {
        _brushKind = (int)brush.Kind;
        _activeBrush = brush;
    }

    private void AddGradientTriangle(Vector2 a, Vector2 b, Vector2 c)
    {
        EnsureCapacity(3, 3);
        int baseVertex = _vertexCount;
        _vertices[_vertexCount++] = CreateVertex(a, a, DrawingColor.White);
        _vertices[_vertexCount++] = CreateVertex(b, b, DrawingColor.White);
        _vertices[_vertexCount++] = CreateVertex(c, c, DrawingColor.White);
        _indices[_indexCount++] = (uint)baseVertex;
        _indices[_indexCount++] = (uint)(baseVertex + 1);
        _indices[_indexCount++] = (uint)(baseVertex + 2);
    }

    private void EndSpecialBrush()
    {
        _brushKind = 0;
        _boundTexture = default;
        _activeBrush = null;
    }

    private void AddTriangle(Vector2 a, Vector2 b, Vector2 c, Vector2 localA, Vector2 localB, Vector2 localC, DrawingBrush brush)
    {
        EndGlyphAtlasBatch();
        DrawingColor ca = EvaluatePaint(brush, localA);
        DrawingColor cb = EvaluatePaint(brush, localB);
        DrawingColor cc = EvaluatePaint(brush, localC);
        AddTriangle(a, b, c, localA, localB, localC, ca, cb, cc);
    }

    private void AddTriangle(Vector2 a, Vector2 b, Vector2 c, Vector2 localA, Vector2 localB, Vector2 localC, DrawingColor color, float opacity)
    {
        float alpha = Math.Clamp(color.A * opacity * _opacity, 0, 1);
        DrawingColor premultiplied = new(color.R * alpha, color.G * alpha, color.B * alpha, alpha);
        EnsureCapacity(3, 3);
        int baseVertex = _vertexCount;
        _vertices[_vertexCount++] = CreateVertex(a, localA, premultiplied);
        _vertices[_vertexCount++] = CreateVertex(b, localB, premultiplied);
        _vertices[_vertexCount++] = CreateVertex(c, localC, premultiplied);
        _indices[_indexCount++] = (uint)baseVertex;
        _indices[_indexCount++] = (uint)(baseVertex + 1);
        _indices[_indexCount++] = (uint)(baseVertex + 2);
    }

    private void AddTriangle(Vector2 a, Vector2 b, Vector2 c, Vector2 localA, Vector2 localB, Vector2 localC,
        DrawingColor colorA, DrawingColor colorB, DrawingColor colorC)
    {
        EnsureCapacity(3, 3);
        int baseVertex = _vertexCount;
        _vertices[_vertexCount++] = CreateVertex(a, localA, Premultiply(colorA));
        _vertices[_vertexCount++] = CreateVertex(b, localB, Premultiply(colorB));
        _vertices[_vertexCount++] = CreateVertex(c, localC, Premultiply(colorC));
        _indices[_indexCount++] = (uint)baseVertex;
        _indices[_indexCount++] = (uint)(baseVertex + 1);
        _indices[_indexCount++] = (uint)(baseVertex + 2);
    }

    private void AddRawQuad(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3,
        Vector2 uv0, Vector2 uv1, Vector2 uv2, Vector2 uv3, DrawingColor tint)
    {
        EnsureCapacity(4, 6);
        int firstVertex = _vertexCount;
        DrawingColor premultipliedTint = Premultiply(tint);
        _vertices[_vertexCount++] = CreateVertex(p0, uv0, premultipliedTint);
        _vertices[_vertexCount++] = CreateVertex(p1, uv1, premultipliedTint);
        _vertices[_vertexCount++] = CreateVertex(p2, uv2, premultipliedTint);
        _vertices[_vertexCount++] = CreateVertex(p3, uv3, premultipliedTint);
        _indices[_indexCount++] = (uint)firstVertex;
        _indices[_indexCount++] = (uint)(firstVertex + 1);
        _indices[_indexCount++] = (uint)(firstVertex + 2);
        _indices[_indexCount++] = (uint)firstVertex;
        _indices[_indexCount++] = (uint)(firstVertex + 2);
        _indices[_indexCount++] = (uint)(firstVertex + 3);
    }

    private void AddMesh(IReadOnlyList<Vector2> vertices, IReadOnlyList<int> indices, DrawingBrush brush)
    {
        if (brush.Kind is DrawingBrushKind.LinearGradient or DrawingBrushKind.RadialGradient)
        {
            DrawGradientMesh(vertices, indices, brush);
            return;
        }
        for (int i = 0; i + 2 < indices.Count; i += 3)
        {
            AddTriangle(vertices[indices[i]], vertices[indices[i + 1]], vertices[indices[i + 2]],
                vertices[indices[i]], vertices[indices[i + 1]], vertices[indices[i + 2]], brush);
        }
    }

    private DrawingQuadVertex CreateVertex(Vector2 position, Vector2 local, DrawingColor color)
    {
        Vector2 transformed = Vector2.Transform(position, _transform);
        return new DrawingQuadVertex(new Aibou.Shaders.Float2(transformed.X, transformed.Y),
            new Aibou.Shaders.Float2(local.X, local.Y),
            new Aibou.Shaders.Float4(color.R, color.G, color.B, color.A));
    }

    private static DrawingColor EvaluatePaint(DrawingBrush brush, Vector2 local)
    {
        if (brush.Kind == DrawingBrushKind.Solid)
        {
            return new DrawingColor(brush.Color.R, brush.Color.G, brush.Color.B, brush.Color.A * brush.Opacity);
        }

        ReadOnlySpan<DrawingGradientStop> stops = brush.Stops.Span;
        if (stops.IsEmpty)
        {
            return DrawingColor.Transparent;
        }

        if (Matrix3x2.Invert(brush.Transform, out Matrix3x2 inverse))
        {
            local = Vector2.Transform(local, inverse);
        }

        float t = brush.Kind == DrawingBrushKind.LinearGradient
            ? GradientParameter(local, brush.Start, brush.End)
            : brush.Radius <= 0 ? 1 : Vector2.Distance(local, brush.Start) / brush.Radius;
        t = brush.ExtendMode switch
        {
            DrawingExtendMode.Repeat => t - MathF.Floor(t),
            DrawingExtendMode.Mirror => Mirror(t),
            _ => Math.Clamp(t, 0, 1)
        };
        if (t <= stops[0].Offset)
        {
            return ApplyBrushOpacity(stops[0].Color, brush.Opacity);
        }

        for (int index = 1; index < stops.Length; index++)
        {
            if (t > stops[index].Offset)
            {
                continue;
            }

            float span = stops[index].Offset - stops[index - 1].Offset;
            float amount = span <= 0 ? 1 : (t - stops[index - 1].Offset) / span;
            return ApplyBrushOpacity(Lerp(stops[index - 1].Color, stops[index].Color, amount), brush.Opacity);
        }
        return ApplyBrushOpacity(stops[^1].Color, brush.Opacity);
    }

    private static DrawingColor ApplyBrushOpacity(DrawingColor color, float opacity) =>
        new(color.R, color.G, color.B, color.A * opacity);

    private void EnsureCapacity(int vertices, int indices)
    {
        if (_uploadedVertexCount + _vertexCount + vertices > _vertices.Length ||
            _uploadedIndexCount + _indexCount + indices > _indices.Length)
        {
            throw new InvalidOperationException("GPU drawing canvas vertex or index buffer capacity exceeded for a single frame.");
        }
    }

    private void Flush()
    {
        if (_indexCount == 0)
        {
            return;
        }

        uint vertexStride = (uint)Unsafe.SizeOf<DrawingQuadVertex>();
        ulong vbOffsetBytes = (ulong)_uploadedVertexCount * vertexStride;
        ulong ibOffsetBytes = (ulong)_uploadedIndexCount * sizeof(uint);
        _device.Device.UploadBufferData(_vertexBuffer, _vertices.AsSpan(0, _vertexCount), vbOffsetBytes);
        _device.Device.UploadBufferData(_indexBuffer, _indices.AsSpan(0, _indexCount), ibOffsetBytes);
        _commands.SetPipeline(_device.GetPipeline(GpuDrawingDevice.ToRHIFormat(_target.PixelFormat), _blendMode));
        _commands.SetVertexBuffer(0, _vertexBuffer, vertexStride);
        SetBindings(_brushKind);
        DrawingFillShader.Bindings.SetImageTexture(_commands,
            _boundTexture.IsValid ? _boundTexture : _device.FallbackTexture);
        DrawingFillShader.Bindings.SetLinearClamp(_commands, RHIBindingSamplerType.Filtering);

        _commands.SetIndexBuffer(_indexBuffer, RHIFormat.R32_UInt);
        _commands.DrawIndexedInstanced((uint)_indexCount, 1u, (uint)_uploadedIndexCount, _uploadedVertexCount, 0u);
        _uploadedVertexCount += _vertexCount;
        _uploadedIndexCount += _indexCount;
        _vertexCount = 0;
        _indexCount = 0;
    }

    private void SetBindings(int brushKind)
    {
        DrawingFillShader.FillConstants constants = new()
        {
            ViewportInverseWidth = 1f / _target.Width,
            ViewportInverseHeight = 1f / _target.Height,
            BrushKind = (uint)brushKind,
            GradientStartX = _blurStep.X,
            GradientStartY = _blurStep.Y,
            ExtendMode = (uint)(_activeBrush?.ExtendMode ?? DrawingExtendMode.Clamp),
            Opacity = brushKind is 3 or 4 ? _activeBrush?.Opacity ?? 1f : _activeBrush is null
                ? 1f
                : Math.Clamp(_activeBrush.Opacity * _opacity, 0, 1)
        };
        if (brushKind is 1 or 2 && _activeBrush is DrawingBrush brush)
        {
            constants.ExtendMode = (uint)brush.ExtendMode;
            constants.GradientStartX = brush.Start.X;
            constants.GradientStartY = brush.Start.Y;
            constants.GradientEndX = brush.End.X;
            constants.GradientEndY = brush.End.Y;
            constants.Radius = brush.Radius;
            Matrix3x2 inverse = Matrix3x2.Identity;
            if (Matrix3x2.Invert(brush.Transform, out Matrix3x2 brushInverse))
            {
                inverse = brushInverse;
            }

            constants.Transform0X = inverse.M11;
            constants.Transform0Y = inverse.M21;
            constants.Transform0Z = inverse.M31;
            constants.Transform1X = inverse.M12;
            constants.Transform1Y = inverse.M22;
            constants.Transform1Z = inverse.M32;
            ReadOnlySpan<DrawingGradientStop> stops = brush.Stops.Span;
            int count = Math.Min(stops.Length, 4);
            constants.StopCount = (uint)count;
            for (int i = 0; i < count; i++)
            {
                DrawingColor premultiplied = stops[i].Color.ToPremultiplied();
                switch (i)
                {
                    case 0:
                        constants.StopPosition0 = stops[i].Offset;
                        constants.Stop0R = premultiplied.R;
                        constants.Stop0G = premultiplied.G;
                        constants.Stop0B = premultiplied.B;
                        constants.Stop0A = premultiplied.A;
                        break;
                    case 1:
                        constants.StopPosition1 = stops[i].Offset;
                        constants.Stop1R = premultiplied.R;
                        constants.Stop1G = premultiplied.G;
                        constants.Stop1B = premultiplied.B;
                        constants.Stop1A = premultiplied.A;
                        break;
                    case 2:
                        constants.StopPosition2 = stops[i].Offset;
                        constants.Stop2R = premultiplied.R;
                        constants.Stop2G = premultiplied.G;
                        constants.Stop2B = premultiplied.B;
                        constants.Stop2A = premultiplied.A;
                        break;
                    case 3:
                        constants.StopPosition3 = stops[i].Offset;
                        constants.Stop3R = premultiplied.R;
                        constants.Stop3G = premultiplied.G;
                        constants.Stop3B = premultiplied.B;
                        constants.Stop3A = premultiplied.A;
                        break;
                }
            }
        }

        DrawingFillShader.Bindings.SetConstants(_commands, in constants);
    }

    private void BindTarget(GpuDrawingTarget target)
    {
        target.ThrowIfDisposed();
        if (target.CurrentState != RHIResourceState.RenderTarget)
        {
            TransitionTarget(target, RHIResourceState.RenderTarget);
        }

        _commands.SetRenderTargets([target.TextureHandle]);
        _commands.SetViewport(new RHIViewport(0, 0, target.Width, target.Height));
        ApplyScissor();
    }

    private void ApplyScissor()
    {
        if (!_hasClip)
        {
            _commands.SetScissor(new RHIScissorRect(0, 0, _target.Width, _target.Height));
            return;
        }
        int left = Math.Clamp((int)MathF.Floor(_clip.X), 0, _target.Width);
        int top = Math.Clamp((int)MathF.Floor(_clip.Y), 0, _target.Height);
        int right = Math.Clamp((int)MathF.Ceiling(_clip.X + _clip.Width), left, _target.Width);
        int bottom = Math.Clamp((int)MathF.Ceiling(_clip.Y + _clip.Height), top, _target.Height);
        _commands.SetScissor(new RHIScissorRect(left, top, right, bottom));
    }

    private static RHITextureHandle GetTexture(IDrawingImage image) => image switch
    {
        GpuDrawingImage gpuImage => gpuImage.TextureHandle,
        GpuDrawingTarget target => target.TextureHandle,
        _ => throw new ArgumentException("The image must be backed by an RHI texture.", nameof(image))
    };

    private void TransitionImageToShaderResource(IDrawingImage image)
    {
        if (image is GpuDrawingTarget target)
        {
            if (target.CurrentState == RHIResourceState.ShaderResource)
            {
                return;
            }

            Span<RHIResourceBarrier> barriers = [RHIResourceBarrier.Transition(target.TextureHandle,
                target.CurrentState, RHIResourceState.ShaderResource)];
            _commands.ResourceBarrier(barriers);
            target.CurrentState = RHIResourceState.ShaderResource;
            // Barriers can end dynamic rendering. Resume the destination pass with its clip.
            BindTarget(_target);
        }
    }

    private void TransitionTarget(GpuDrawingTarget target, RHIResourceState state)
    {
        if (target.CurrentState == state)
        {
            return;
        }

        Span<RHIResourceBarrier> barriers = [RHIResourceBarrier.Transition(target.TextureHandle, target.CurrentState, state)];
        _commands.ResourceBarrier(barriers);
        target.CurrentState = state;
    }

    private DrawingColor Premultiply(DrawingColor color)
    {
        float alpha = Math.Clamp(color.A * _opacity, 0, 1);
        return new DrawingColor(color.R * alpha, color.G * alpha, color.B * alpha, alpha);
    }

    private static DrawingColor Lerp(DrawingColor from, DrawingColor to, float amount) =>
        new(from.R + (to.R - from.R) * amount, from.G + (to.G - from.G) * amount,
            from.B + (to.B - from.B) * amount, from.A + (to.A - from.A) * amount);

    private static float GradientParameter(Vector2 point, Vector2 start, Vector2 end)
    {
        Vector2 delta = end - start;
        float lengthSquared = delta.LengthSquared();
        return lengthSquared <= 0 ? 0 : Vector2.Dot(point - start, delta) / lengthSquared;
    }

    private static float Mirror(float value)
    {
        float repeated = value - MathF.Floor(value * 0.5f) * 2;
        return repeated <= 1 ? repeated : 2 - repeated;
    }

    private static DrawingRect TransformBounds(DrawingRect rect, Matrix3x2 transform)
    {
        Vector2 a = Vector2.Transform(rect.Min, transform);
        Vector2 b = Vector2.Transform(new Vector2(rect.X + rect.Width, rect.Y), transform);
        Vector2 c = Vector2.Transform(rect.Max, transform);
        Vector2 d = Vector2.Transform(new Vector2(rect.X, rect.Y + rect.Height), transform);
        float left = MathF.Min(MathF.Min(a.X, b.X), MathF.Min(c.X, d.X));
        float top = MathF.Min(MathF.Min(a.Y, b.Y), MathF.Min(c.Y, d.Y));
        float right = MathF.Max(MathF.Max(a.X, b.X), MathF.Max(c.X, d.X));
        float bottom = MathF.Max(MathF.Max(a.Y, b.Y), MathF.Max(c.Y, d.Y));
        return new DrawingRect(left, top, right - left, bottom - top);
    }

    private static DrawingRect Intersect(DrawingRect left, DrawingRect right)
    {
        float x = MathF.Max(left.X, right.X);
        float y = MathF.Max(left.Y, right.Y);
        return new DrawingRect(x, y, MathF.Max(0, MathF.Min(left.X + left.Width, right.X + right.Width) - x),
            MathF.Max(0, MathF.Min(left.Y + left.Height, right.Y + right.Height) - y));
    }

    internal void PrepareTargetForSampling()
    {
        ThrowIfDisposed();
        while (_layers.Count > 0)
        {
            PopLayer();
        }

        Flush();
        if (_target.CurrentState != RHIResourceState.ShaderResource)
        {
            Span<RHIResourceBarrier> barrier =
            [
                RHIResourceBarrier.Transition(_target.TextureHandle, _target.CurrentState, RHIResourceState.ShaderResource)
            ];
            _commands.ResourceBarrier(barrier);
            _target.CurrentState = RHIResourceState.ShaderResource;
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            while (_layers.Count > 0)
            {
                PopLayer();
            }

            Flush();
            if (_ownsCommandList)
            {
                _device.Device.Submit(_commands);
            }
        }
        finally
        {
            if (_ownsCommandList && _glyphPins is not null)
            {
                GpuGlyphAtlas.ReleasePins(_glyphPins, _glyphPinCount);
                _glyphPins = null;
                _glyphPinCount = 0;
            }

            foreach (GpuDrawingTarget layerTarget in _layerTargets)
            {
                layerTarget.Dispose();
            }

            _disposed = true;
        }
    }

    private readonly record struct CanvasState(Matrix3x2 Transform, float Opacity, DrawingBlendMode BlendMode,
        DrawingAntialiasMode AntialiasMode, DrawingSamplingMode SamplingMode, DrawingRect Clip, bool HasClip);

    private readonly record struct LayerFrame(GpuDrawingTarget Parent, DrawingLayerDesc Description,
        Matrix3x2 Transform, float Opacity, DrawingBlendMode BlendMode, DrawingRect Clip, bool HasClip);
}
