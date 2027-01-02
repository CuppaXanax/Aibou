using Aibou.Avalonia.Rhi;
using Aibou.IntegrationTests;
using Aibou.RHI;
using Aibou.RHI.Vulkan;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using StbImageSharp;
using Rhi = Aibou.Avalonia.Rhi;
using Xunit;

namespace Aibou.ShaderToy.Tests;

public class RendererTests
{
    [Fact]
    public void TypefaceSelectionUsesRealBoldMonospaceAndFallbackGlyphs()
    {
        var assets = new StandardAssetLoader(typeof(RendererTests).Assembly);
        Stream Inter(string style) => assets.Open(new Uri($"avares://Avalonia.Fonts.Inter/Assets/Inter-{style}.ttf"));
        Stream Mono() => assets.Open(new Uri(
            "avares://Murml.Fonts.JetBrainsMono/Assets/JetBrainsMono-2.304/fonts/ttf/JetBrainsMono-Regular.ttf"));
        var fonts = new Rhi.FontManager(new RhiFont(() => Inter("Regular")),
            new RhiFont(() => Inter("Bold"), FontWeight.Bold), new RhiFont(Mono));
        Assert.True(fonts.TryCreateGlyphTypeface("Inter", FontStyle.Normal, FontWeight.Bold, FontStretch.Normal, out var bold));
        Assert.True(fonts.TryCreateGlyphTypeface("JetBrains Mono", FontStyle.Normal, FontWeight.Normal, FontStretch.Normal, out var mono));
        Assert.True(fonts.TryCreateGlyphTypeface("Inter", FontStyle.Normal, FontWeight.Normal, FontStretch.Normal, out var regular));
        using var regularFace = (Rhi.Font)regular;
        using var boldFace = (Rhi.Font)bold;
        using var monoFace = (Rhi.Font)mono;
        Assert.NotEqual(regularFace.Face.OpenTypeData, boldFace.Face.OpenTypeData);
        Assert.Equal(FontWeight.Bold, boldFace.Weight);
        Assert.True(monoFace.Face.TryGetGlyphId('i', out uint i));
        Assert.True(monoFace.Face.TryGetGlyphId('W', out uint w));
        Assert.Equal(monoFace.Face.GetGlyphMetrics(i, 16).Advance, monoFace.Face.GetGlyphMetrics(w, 16).Advance);
        int missing = Enumerable.Range(0x20, 0x2000).First(code =>
            !monoFace.Face.TryGetGlyphId(code, out _) && regularFace.Face.TryGetGlyphId(code, out _));
        Assert.True(fonts.TryMatchCharacter(missing, FontStyle.Normal, FontWeight.Normal, FontStretch.Normal,
            "JetBrains Mono", null, out var fallback));
        using (fallback)
        {
            Assert.Same(regular, fallback);
        }
        using var presenter = new RhiPresenter();
        var backend = new RenderBackend(presenter);
        using var scope = AvaloniaLocator.EnterScope();
        AvaloniaLocator.CurrentMutable.Bind<IPlatformRenderInterface>().ToConstant(backend);
        var typeface = new GlyphTypeface(monoFace, FontSimulations.None);
        using var run = new GlyphRun(typeface, 18, "W".AsMemory(), new ushort[] { (ushort)w }, new Point(20, 32));
        var outline = backend.BuildGlyphRunGeometry(run);
        Assert.True(outline.Bounds.Width > 5);
        Assert.True(outline.Bounds.X >= 19);
        Assert.True(outline.Bounds.Y < 32);
    }

    [Fact]
    public void AppendingUnfilledFigurePreservesExistingFillAndNewStroke()
    {
        using var presenter = new RhiPresenter();
        var backend = new RenderBackend(presenter);
        var first = backend.CreateRectangleGeometry(new(0, 0, 10, 10));
        using var builder = backend.CreateStreamGeometryBuilder(first);
        builder.BeginFigure(new(20, 0), false);
        builder.LineTo(new(30, 0), true);
        builder.LineTo(new(30, 10), true);
        builder.EndFigure(true);
        var result = builder.ToGeometry();
        Assert.True(result.FillContains(new(4, 4)));
        Assert.False(result.FillContains(new(28, 3)));
        Assert.True(result.GetWidenedGeometry(new Pen(Brushes.Red, 2)).FillContains(new(25, 0)));
    }

    [Fact]
    public void GeometryGroupHonoursEvenOddAndNonZeroFillRules()
    {
        using var presenter = new RhiPresenter();
        var backend = new RenderBackend(presenter);
        var outer = backend.CreateRectangleGeometry(new(0, 0, 16, 16));
        var inner = backend.CreateRectangleGeometry(new(4, 4, 8, 8));
        var hollow = backend.CreateGeometryGroup(FillRule.EvenOdd, [outer, inner]);
        var solid = backend.CreateGeometryGroup(FillRule.NonZero, [outer, inner]);
        Assert.False(hollow.FillContains(new Point(6, 6)));
        Assert.True(solid.FillContains(new Point(6, 6)));
        Assert.True(hollow.FillContains(new Point(2, 6)));
    }

    [Fact]
    public void BitmapStrideBgraPremultiplicationAndResizeSurvivePngRoundTrip()
    {
        using var presenter = new RhiPresenter();
        var backend = new RenderBackend(presenter);
        using var source = backend.CreateWriteableBitmap(new(2, 1), new(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var frame = source.Lock())
        {
            System.Runtime.InteropServices.Marshal.Copy(new byte[] { 0, 0, 128, 128, 255, 0, 0, 255 }, 0, frame.Address, 8);
        }
        using var png = new MemoryStream();
        source.Save(png, null!);
        png.Position = 0;
        using var resized = backend.LoadBitmapToWidth(png, 4, BitmapInterpolationMode.None);
        Assert.Equal(new PixelSize(4, 2), resized.PixelSize);
        using var output = new MemoryStream();
        resized.Save(output, null!);
        output.Position = 0;
        var image = ImageResult.FromStream(output, ColorComponents.RedGreenBlueAlpha);
        Assert.Equal(new byte[] { 255, 0, 0, 128 }, image.Data[..4]);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, image.Data[^4..]);
    }

    [Fact]
    [Trait("Category", "Gpu")]
    public void VulkanGroupAlphaGradientAndClipMatchExpectedPixels()
    {
        if (!VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            throw Xunit.Sdk.SkipException.ForSkip("Vulkan runtime or SPIR-V compiler unavailable.");
        }
        using var device = new VulkanRHIDevice(new VulkanRHIOptions { EnableValidation = true });
        using var presenter = new RhiPresenter();
        presenter.Attach(device, new SpirvDxcShaderCompiler(), 0, new Viewport());
        var backend = new RenderBackend(presenter);
        using var target = backend.CreateRenderTargetBitmap(new(64, 64), new(96, 96));
        using (var canvas = target.CreateDrawingContext())
        {
            canvas.Clear(Colors.Black);
            canvas.PushOpacity(0.5, null);
            canvas.DrawRectangle(Brushes.Red, null, new RoundedRect(new Rect(0, 0, 24, 32)), default);
            canvas.DrawRectangle(Brushes.Blue, null, new RoundedRect(new Rect(8, 0, 24, 32)), default);
            canvas.PopOpacity();
            canvas.PushGeometryClip(backend.CreateEllipseGeometry(new Rect(32, 0, 32, 32)));
            canvas.DrawRectangle(Brushes.White, null, new RoundedRect(new Rect(32, 0, 32, 32)), default);
            canvas.PopGeometryClip();
            var gradient = new LinearGradientBrush
            {
                StartPoint = RelativePoint.TopLeft, EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops = [new GradientStop(Colors.Black, 0), new GradientStop(Colors.White, 1)]
            };
            canvas.DrawRectangle(gradient, null, new RoundedRect(new Rect(0, 32, 64, 32)), default);
            canvas.DrawRectangle(Brushes.Red, null, new RoundedRect(new Rect(4, 36, 24, 24), 12), default);
        }
        device.WaitIdle();
        using var png = new MemoryStream();
        target.Save(png, null!);
        png.Position = 0;
        byte[] bytes = ImageResult.FromStream(png, ColorComponents.RedGreenBlueAlpha).Data;
        int Channel(int x, int y, int c = 0) => bytes[(y * 64 + x) * 4 + c];
        Assert.InRange(Channel(4, 12), 126, 129);
        Assert.Equal(0, Channel(16, 12));
        Assert.InRange(Channel(16, 12, 2), 126, 129);
        Assert.Equal(0, Channel(33, 1));
        Assert.Equal(255, Channel(48, 16));
        Assert.InRange(Channel(32, 48), 125, 132);
        for (int y = 41; y < 55; y++)
        {
            for (int x = 9; x < 23; x++)
            {
                Assert.Equal(255, Channel(x, y));
            }
        }
        Assert.Equal(0, device.ValidationErrorCount);
    }

    [Fact]
    [Trait("Category", "Gpu")]
    public void VulkanRegionsMasksLayersAsymmetricCornersAndShadowsPreserveCoverage()
    {
        if (!VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            throw Xunit.Sdk.SkipException.ForSkip("Vulkan runtime or SPIR-V compiler unavailable.");
        }
        using var device = new VulkanRHIDevice(new VulkanRHIOptions { EnableValidation = true });
        using var presenter = new RhiPresenter();
        presenter.Attach(device, new SpirvDxcShaderCompiler(), 0, new Viewport());
        var backend = new RenderBackend(presenter);
        using var target = backend.CreateRenderTargetBitmap(new(80, 80), new(96, 96));
        using var region = backend.CreateRegion();
        region.AddRect(new LtrbPixelRect { Left = 0, Top = 0, Right = 8, Bottom = 16 });
        region.AddRect(new LtrbPixelRect { Left = 16, Top = 0, Right = 24, Bottom = 16 });
        using var bitmap = backend.CreateWriteableBitmap(new(1, 1), new(96, 96), PixelFormat.Rgba8888, AlphaFormat.Premul);
        using (var frame = bitmap.Lock())
        {
            System.Runtime.InteropServices.Marshal.WriteInt32(frame.Address, unchecked((int)0xff0000ff));
        }
        using var scope = AvaloniaLocator.EnterScope();
        AvaloniaLocator.CurrentMutable.Bind<IPlatformRenderInterface>().ToConstant(backend);
        using var encoded = new MemoryStream();
        bitmap.Save(encoded, null!);
        encoded.Position = 0;
        using var source = new Bitmap(encoded);
        using var layer = backend.CreateRenderTargetBitmap(new(16, 16), new(96, 96));
        using (var canvas = layer.CreateDrawingContext())
        {
            canvas.Clear(Colors.Blue);
            canvas.DrawRectangle(Brushes.Red, null, new RoundedRect(new Rect(8, 0, 8, 16)), default);
        }
        using (var canvas = target.CreateDrawingContext())
        {
            canvas.Clear(Colors.Black);
            canvas.PushClip(region);
            canvas.DrawBitmap(bitmap, 1, new Rect(0, 0, 1, 1), new Rect(0, 0, 24, 16));
            canvas.PopClip();
            canvas.PushOpacityMask(new SolidColorBrush(Colors.White, 0.5), new Rect(24, 0, 8, 16));
            canvas.DrawBitmap(layer, 1, new Rect(0, 0, 16, 16), new Rect(24, 0, 16, 16));
            canvas.PopOpacityMask();
            canvas.DrawBitmap(layer, Brushes.White, new Rect(8, 0, 8, 16), new Rect(0, 20, 16, 8));
            canvas.DrawRectangle(new ConicGradientBrush
            {
                GradientStops = [new GradientStop(Colors.Black, 0), new GradientStop(Colors.White, 1)]
            }, null, new RoundedRect(new Rect(20, 20, 8, 8)), default);
            var rounded = new RoundedRect(new Rect(40, 0, 32, 24), 12, 0, 0, 0);
            canvas.PushClip(rounded);
            canvas.DrawRectangle(Brushes.White, null, new RoundedRect(rounded.Rect), default);
            canvas.PopClip();
            canvas.DrawRectangle(Brushes.Blue, null, new RoundedRect(new Rect(12, 32, 24, 24)),
                new BoxShadows(new BoxShadow { OffsetX = 12, Blur = 4, Color = Colors.Red }));
            canvas.DrawLine(new Pen(Brushes.White, 4, new DashStyle([2, 2], 0), PenLineCap.Square),
                new(8, 72), new(64, 72));
            canvas.DrawRectangle(new ImageBrush(source), null, new RoundedRect(new Rect(56, 32, 16, 16)), default);
            canvas.DrawRectangle(new RadialGradientBrush
            {
                GradientStops = [new GradientStop(Colors.White, 0), new GradientStop(Colors.Black, 1)]
            }, null, new RoundedRect(new Rect(56, 48, 16, 16)), default);
        }
        device.WaitIdle();
        using var png = new MemoryStream();
        target.Save(png, null!);
        png.Position = 0;
        byte[] bytes = ImageResult.FromStream(png, ColorComponents.RedGreenBlueAlpha).Data;
        int Channel(int x, int y, int c = 0) => bytes[(y * 80 + x) * 4 + c];
        Assert.Equal(255, Channel(4, 8));
        Assert.Equal(0, Channel(12, 8));
        Assert.Equal(255, Channel(20, 8));
        Assert.InRange(Channel(28, 8, 2), 126, 129);
        Assert.Equal(0, Channel(36, 8, 2));
        Assert.Equal(255, Channel(2, 24));
        Assert.Equal(255, Channel(24, 24));
        Assert.Equal(0, Channel(24, 24, 1));
        Assert.Equal(255, Channel(24, 24, 2));
        Assert.Equal(0, Channel(41, 1));
        Assert.Equal(255, Channel(70, 1));
        Assert.Equal(255, Channel(24, 44, 2));
        Assert.InRange(Channel(47, 44), 90, 220);
        Assert.Equal(255, Channel(7, 72));
        Assert.Equal(0, Channel(20, 72));
        Assert.Equal(255, Channel(60, 36));
        Assert.InRange(Channel(64, 56), 220, 255);
        Assert.Equal(0, Channel(56, 48));
        Assert.Equal(0, device.ValidationErrorCount);
    }

    private sealed class Viewport : IRhiViewportSource
    {
        public bool NeedsFrame => false;
        public void Draw(IRHICommandList commands, RHITextureHandle target, PixelSize size) => throw new InvalidOperationException();
    }
}
