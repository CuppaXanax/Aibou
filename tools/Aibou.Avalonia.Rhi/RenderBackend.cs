using Aibou.Drawing;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using Avalonia.Platform;
using Avalonia.Platform.Surfaces;

namespace Aibou.Avalonia.Rhi;

public static class RhiAppBuilder
{
    /// <summary>Register only Avalonia.Browser's runtime and input services, without its default renderer.</summary>
    public static AppBuilder UseBrowserWindowing(this AppBuilder builder, System.Reflection.Assembly browser)
    {
        // 12.2.2 UseBrowser unconditionally calls UseSkia. PreSetupBrowser skips that call when
        // the windowing initializer is already bound. Keep the two private hooks with the adapter.
        var runtime = browser.GetType("Avalonia.Browser.BrowserRuntimePlatformServices", throwOnError: true)!;
        var platform = browser.GetType("Avalonia.Browser.BrowserWindowingPlatform", throwOnError: true)!;
        var configure = runtime.GetMethod("UseBrowserRuntimePlatformSubsystem")!.CreateDelegate<Func<AppBuilder, AppBuilder>>();
        var register = platform.GetMethod("Register")!.CreateDelegate<Action>();
        return configure(builder).UseWindowingSubsystem(register, "Browser");
    }

    /// <summary>Bind one application-owned presenter. The windowing subsystem must render on the UI thread.</summary>
    public static AppBuilder UseAibou(this AppBuilder builder, RhiPresenter presenter, Func<Stream> openFont,
        params RhiFont[] additionalFonts) =>
        builder.UseHarfBuzz().UseRenderingSubsystem(() =>
        {
            AvaloniaLocator.CurrentMutable.Bind<IFontManagerImpl>().ToConstant(new FontManager([new(openFont), .. additionalFonts]));
            AvaloniaLocator.CurrentMutable.Bind<IPlatformRenderInterface>().ToConstant(new RenderBackend(presenter));
        }, "Aibou");
}

internal sealed class RenderBackend(RhiPresenter presenter) : IPlatformRenderInterface
{
    public IPlatformRenderInterfaceContext CreateBackendContext(IPlatformGraphicsContext? context) => new BackendContext(presenter);
    public IGlyphRunImpl CreateGlyphRun(GlyphTypeface typeface, double size, IReadOnlyList<GlyphInfo> glyphs, Point origin) =>
        new PositionedRun(typeface, size, glyphs, origin);
    public IGeometryImpl CreateEllipseGeometry(Rect rect) => new PathGeometry(DrawingPath.CreateEllipse(rect.Ellipse()));
    public IGeometryImpl CreateLineGeometry(Point start, Point end) =>
        new PathGeometry(DrawingPath.CreatePolyline([start.Value(), end.Value()]));
    public IGeometryImpl CreateRectangleGeometry(Rect rect) => new PathGeometry(DrawingPath.CreateRect(rect.Value()));
    public IStreamGeometryBuilder CreateStreamGeometryBuilder(IGeometryImpl? existing) => new PathBuilder(existing);
    public IGeometryImpl CreateCombinedGeometry(GeometryCombineMode mode, IGeometryImpl first, IGeometryImpl second) =>
        new PathGeometry(DrawingPathBoolean.Combine(first.Path(), second.Path(), mode switch
        {
            GeometryCombineMode.Union => DrawingBooleanOp.Union,
            GeometryCombineMode.Intersect => DrawingBooleanOp.Intersection,
            GeometryCombineMode.Exclude => DrawingBooleanOp.Difference,
            GeometryCombineMode.Xor => DrawingBooleanOp.ExclusiveOr,
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        }));
    public bool SupportsIndividualRoundRects => true;
    public bool SupportsRegions => true;
    public AlphaFormat DefaultAlphaFormat => AlphaFormat.Premul;
    public PixelFormat DefaultPixelFormat => PixelFormat.Rgba8888;
    public bool IsSupportedBitmapPixelFormat(PixelFormat format) => format == PixelFormat.Rgba8888 || format == PixelFormat.Bgra8888;

    public IPlatformRenderInterfaceRegion CreateRegion() => new Region();
    public IGeometryImpl BuildGlyphRunGeometry(GlyphRun run)
    {
        var face = ((Font)run.GlyphTypeface.PlatformTypeface).Face;
        var path = new DrawingPathBuilder { FillRule = DrawingFillRule.NonZero };
        var glyph = new DrawingPathBuilder();
        double x = run.BaselineOrigin.X;
        foreach (var item in run.GlyphInfos)
        {
            glyph.Reset();
            if (face.TryGetGlyphOutline(item.GlyphIndex, (float)run.FontRenderingEmSize, glyph))
            {
                path.AddPath(glyph.Build().Transform(System.Numerics.Matrix3x2.CreateTranslation(
                    (float)(x + item.GlyphOffset.X), (float)(run.BaselineOrigin.Y - item.GlyphOffset.Y))));
            }
            x += item.GlyphAdvance;
        }
        return new PathGeometry(path.Build());
    }
    public IGeometryImpl CreateGeometryGroup(FillRule rule, IReadOnlyList<IGeometryImpl> children)
    {
        var fill = new DrawingPathBuilder { FillRule = rule == FillRule.EvenOdd ? DrawingFillRule.EvenOdd : DrawingFillRule.NonZero };
        var stroke = new DrawingPathBuilder();
        foreach (var child in children)
        {
            fill.AddPath(child.Path());
            stroke.AddPath(child.Outline());
        }
        return new PathGeometry(stroke.Build(), fill.Build());
    }
    public IRenderTargetBitmapImpl CreateRenderTargetBitmap(PixelSize size, Vector dpi) =>
        new RhiBitmap(presenter, size, dpi, DefaultPixelFormat, DefaultAlphaFormat);
    public IWriteableBitmapImpl CreateWriteableBitmap(PixelSize size, Vector dpi, PixelFormat format, AlphaFormat alpha) =>
        new RhiBitmap(presenter, size, dpi, format, alpha);
    public IBitmapImpl LoadBitmap(string path) => LoadWriteableBitmap(path);
    public IBitmapImpl LoadBitmap(Stream stream) => LoadWriteableBitmap(stream);
    public IWriteableBitmapImpl LoadWriteableBitmap(string path)
    {
        using var stream = File.OpenRead(path);
        return LoadWriteableBitmap(stream);
    }
    public IWriteableBitmapImpl LoadWriteableBitmap(Stream stream) => RhiBitmap.Load(presenter, stream);
    public IBitmapImpl LoadBitmapToWidth(Stream stream, int width, BitmapInterpolationMode mode) =>
        LoadWriteableBitmapToWidth(stream, width, mode);
    public IBitmapImpl LoadBitmapToHeight(Stream stream, int height, BitmapInterpolationMode mode) =>
        LoadWriteableBitmapToHeight(stream, height, mode);
    public IWriteableBitmapImpl LoadWriteableBitmapToWidth(Stream stream, int width, BitmapInterpolationMode mode) =>
        LoadResized(stream, width, null, mode);
    public IWriteableBitmapImpl LoadWriteableBitmapToHeight(Stream stream, int height, BitmapInterpolationMode mode) =>
        LoadResized(stream, null, height, mode);
    private RhiBitmap LoadResized(Stream stream, int? width, int? height, BitmapInterpolationMode mode)
    {
        using var source = RhiBitmap.Load(presenter, stream);
        return source.Resize(width, height, mode);
    }
    public IBitmapImpl ResizeBitmap(IBitmapImpl input, PixelSize size, BitmapInterpolationMode mode) =>
        ((RhiBitmap)input).Resize(size.Width, size.Height, mode);
    public IBitmapImpl LoadBitmap(PixelFormat format, AlphaFormat alpha, nint address, PixelSize size, Vector dpi, int stride)
    {
        int row = checked(size.Width * 4);
        ArgumentOutOfRangeException.ThrowIfLessThan(stride, row);
        byte[] pixels = new byte[checked(row * size.Height)];
        for (int y = 0; y < size.Height; y++)
        {
            System.Runtime.InteropServices.Marshal.Copy(address + checked(y * stride), pixels, y * row, row);
        }
        return new RhiBitmap(presenter, size, dpi, format, alpha, pixels);
    }
}

internal sealed class BackendContext(RhiPresenter presenter) : IPlatformRenderInterfaceContext
{
    public bool IsLost => presenter.IsLost;
    public object? TryGetFeature(Type type) => null;
    public IReadOnlyDictionary<Type, object> PublicFeatures { get; } = new Dictionary<Type, object>();
    public PixelSize? MaxOffscreenRenderTargetPixelSize => null;
    public bool IsReadyToCreateRenderTarget(IEnumerable<IPlatformRenderSurface> surfaces) => !presenter.IsLost;
    public IRenderTarget CreateRenderTarget(IEnumerable<IPlatformRenderSurface> surfaces) => new WindowTarget(presenter);
    public IDrawingContextLayerImpl CreateOffscreenRenderTarget(PixelSize size, Vector dpi, bool isLayer) =>
        new RhiBitmap(presenter, size, dpi, PixelFormat.Rgba8888, AlphaFormat.Premul);
    public void Dispose() { }
}

internal sealed class WindowTarget(RhiPresenter presenter) : IRenderTarget
{
    // The UI textures survive presentation. On UI changes request a full recording of both
    // islands; the original split point can move or disappear when layout changes.
    public RenderTargetProperties Properties => new() { IsSuitableForDirectRendering = true, RetainsPreviousFrameContents = true };
    public PlatformRenderTargetState PlatformRenderTargetState =>
        presenter.IsLost ? PlatformRenderTargetState.Corrupted : PlatformRenderTargetState.Ready;
    public IDrawingContextImpl CreateDrawingContext(IRenderTarget.RenderTargetSceneInfo scene,
        out RenderTargetDrawingContextProperties properties)
    {
        properties = default;
        return new CanvasContext(presenter, scene.Size, scene.Scaling);
    }
    public void Dispose() { }
}
