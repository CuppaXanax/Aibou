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
    public static AppBuilder UseAibou(this AppBuilder builder, RhiPresenter presenter, Func<Stream> openFont) =>
        builder.UseHarfBuzz().UseRenderingSubsystem(() =>
        {
            AvaloniaLocator.CurrentMutable.Bind<IFontManagerImpl>().ToConstant(new FontManager(openFont));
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
    public IStreamGeometryBuilder CreateStreamGeometryBuilder(IGeometryImpl? existing) => new PathBuilder();
    public IGeometryImpl CreateCombinedGeometry(GeometryCombineMode mode, IGeometryImpl first, IGeometryImpl second) =>
        new PathGeometry(DrawingPathBoolean.Combine(first.Path(), second.Path(), mode switch
        {
            GeometryCombineMode.Union => DrawingBooleanOp.Union,
            GeometryCombineMode.Intersect => DrawingBooleanOp.Intersection,
            GeometryCombineMode.Exclude => DrawingBooleanOp.Difference,
            GeometryCombineMode.Xor => DrawingBooleanOp.ExclusiveOr,
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        }));
    public bool SupportsIndividualRoundRects => false;
    public bool SupportsRegions => false;
    public AlphaFormat DefaultAlphaFormat => AlphaFormat.Premul;
    public PixelFormat DefaultPixelFormat => PixelFormat.Rgba8888;
    public bool IsSupportedBitmapPixelFormat(PixelFormat format) => false;

    public IPlatformRenderInterfaceRegion CreateRegion() => throw new NotSupportedException();
    public IGeometryImpl BuildGlyphRunGeometry(GlyphRun run) => throw new NotSupportedException();
    public IGeometryImpl CreateGeometryGroup(FillRule rule, IReadOnlyList<IGeometryImpl> children) => throw new NotSupportedException();
    public IRenderTargetBitmapImpl CreateRenderTargetBitmap(PixelSize size, Vector dpi) => throw new NotSupportedException();
    public IWriteableBitmapImpl CreateWriteableBitmap(PixelSize size, Vector dpi, PixelFormat format, AlphaFormat alpha) =>
        throw new NotSupportedException();
    public IBitmapImpl LoadBitmap(string path) => throw new NotSupportedException();
    public IBitmapImpl LoadBitmap(Stream stream) => throw new NotSupportedException();
    public IWriteableBitmapImpl LoadWriteableBitmap(string path) => throw new NotSupportedException();
    public IWriteableBitmapImpl LoadWriteableBitmap(Stream stream) => throw new NotSupportedException();
    public IBitmapImpl LoadBitmapToWidth(Stream stream, int width, BitmapInterpolationMode mode) => throw new NotSupportedException();
    public IBitmapImpl LoadBitmapToHeight(Stream stream, int height, BitmapInterpolationMode mode) => throw new NotSupportedException();
    public IWriteableBitmapImpl LoadWriteableBitmapToWidth(Stream stream, int width, BitmapInterpolationMode mode) =>
        throw new NotSupportedException();
    public IWriteableBitmapImpl LoadWriteableBitmapToHeight(Stream stream, int height, BitmapInterpolationMode mode) =>
        throw new NotSupportedException();
    public IBitmapImpl ResizeBitmap(IBitmapImpl input, PixelSize size, BitmapInterpolationMode mode) => throw new NotSupportedException();
    public IBitmapImpl LoadBitmap(PixelFormat format, AlphaFormat alpha, nint address, PixelSize size, Vector dpi, int stride) =>
        throw new NotSupportedException();
}

internal sealed class BackendContext(RhiPresenter presenter) : IPlatformRenderInterfaceContext
{
    public bool IsLost => false;
    public object? TryGetFeature(Type type) => null;
    public IReadOnlyDictionary<Type, object> PublicFeatures { get; } = new Dictionary<Type, object>();
    public PixelSize? MaxOffscreenRenderTargetPixelSize => null;
    public bool IsReadyToCreateRenderTarget(IEnumerable<IPlatformRenderSurface> surfaces) => true;
    public IRenderTarget CreateRenderTarget(IEnumerable<IPlatformRenderSurface> surfaces) => new WindowTarget(presenter);
    public IDrawingContextLayerImpl CreateOffscreenRenderTarget(PixelSize size, Vector dpi, bool isLayer) =>
        throw new NotSupportedException("The Aibou presenter requires direct composition.");
    public void Dispose() { }
}

internal sealed class WindowTarget(RhiPresenter presenter) : IRenderTarget
{
    // The UI textures survive presentation. On UI changes request a full recording of both
    // islands; the original split point can move or disappear when layout changes.
    public RenderTargetProperties Properties => new() { IsSuitableForDirectRendering = true, RetainsPreviousFrameContents = true };
    public PlatformRenderTargetState PlatformRenderTargetState => PlatformRenderTargetState.Ready;
    public IDrawingContextImpl CreateDrawingContext(IRenderTarget.RenderTargetSceneInfo scene,
        out RenderTargetDrawingContextProperties properties)
    {
        properties = default;
        return new CanvasContext(presenter, scene.Size, scene.Scaling);
    }
    public void Dispose() { }
}
