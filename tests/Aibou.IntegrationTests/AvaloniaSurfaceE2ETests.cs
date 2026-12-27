using System.Numerics;
using Aibou.Plugin.Avalonia;
using Aibou.Rendering;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.Surfaces;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using R3;
using Xunit;

namespace Aibou.IntegrationTests;

/// <summary>
/// End-to-end tests verifying real Avalonia Headless + Skia software rasterization with Cysharp R3 reactive state
/// composited through <see cref="SurfaceCompositor"/> in both 2D screen space and 3D XR world space.
/// </summary>
[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class AvaloniaSurfaceE2ETests
{
    [Fact]
    public void AvaloniaSurface_HeadlessSkiaWithR3_RendersPixels_UpdatesReactively_AndHitTests2DAnd3D()
    {
        AvaloniaHeadlessRuntime.EnsureInitialized();

        using var statusText = new ReactiveProperty<string>("AIBOU READY");
        int buttonClicks = 0;

        var titleBlock = new TextBlock
        {
            FontSize = 22,
            Foreground = Brushes.White,
            Margin = new Thickness(12)
        };
        using IDisposable textSub = statusText.Subscribe(value => titleBlock.Text = value);

        var actionButton = new Button
        {
            Content = "LAUNCH",
            Width = 140,
            Height = 40,
            Margin = new Thickness(12, 0, 12, 12)
        };
        actionButton.Click += (_, _) =>
        {
            buttonClicks++;
            statusText.Value = $"LAUNCHED #{buttonClicks}";
        };

        var panel = new StackPanel
        {
            Background = new SolidColorBrush(Color.FromArgb(255, 24, 30, 46)),
            Children =
            {
                titleBlock,
                actionButton
            }
        };

        using var host = new AvaloniaSurfaceHost();
        AvaloniaSurface surface = host.CreateSurface(new SurfaceId(100), "avalonia-panel", 320, 160, panel);

        // Mount the Avalonia surface in SurfaceCompositor for both 2D screen and 3D XR raycast hit-testing.
        var compositor = new SurfaceCompositor();
        SurfaceLayer layer2D = SurfaceLayer.CreateScreen2D(surface, new Vector2(100, 50), new Vector2(320, 160), zOrder: 5);
        SurfaceLayer layer3D = SurfaceLayer.CreateWorld3D(
            surface,
            new SurfaceTransform3D(
                Position: new Vector3(0f, 0f, -2f),
                Rotation: Quaternion.Identity,
                PhysicalSizeMeters: new Vector2(1.6f, 0.8f)));
        compositor.AddLayer(layer2D);
        compositor.AddLayer(layer3D);

        // Frame 1: render via Skia and verify non-empty RGBA8 pixels.
        host.RenderAll();
        ulong version1 = surface.Version;
        Assert.True(version1 > 0);
        Assert.True(surface.IsDirty);
        SurfaceDirtyRect dirty1 = surface.ConsumeDirtyRect();
        Assert.Equal(new SurfaceDirtyRect(0, 0, 320, 160), dirty1);

        byte[] frame1 = surface.ReadRgba8Pixels().ToArray();
        Assert.Equal(320 * 160 * 4, frame1.Length);
        Assert.True(CountNonTransparentPixels(frame1) > 10_000, "Expected Skia to rasterize visible non-transparent RGBA8 pixels.");

        // Verify 2D hit-test and 3D XR spatial raycast hit-test both resolve this Avalonia surface accurately.
        Assert.True(compositor.TryHitTest2D(new Vector2(260, 130), out SurfaceHitResult hit2D));
        Assert.Same(layer2D, hit2D.Layer);
        Assert.Equal(160f, hit2D.LocalX, 2);
        Assert.Equal(80f, hit2D.LocalY, 2);

        Assert.True(compositor.TryHitTest3D(Vector3.Zero, new Vector3(0f, 0f, -1f), out SurfaceHitResult hit3D));
        Assert.Same(layer3D, hit3D.Layer);
        Assert.Equal(160f, hit3D.LocalX, 2);
        Assert.Equal(80f, hit3D.LocalY, 2);

        // Update the R3 ReactiveProperty<string>, render Frame 2, and assert Version incremented and pixels visibly changed.
        statusText.Value = "XR PANEL ACTIVE 999";
        surface.RenderFrame();
        Assert.True(surface.Version > version1);

        byte[] frame2 = surface.ReadRgba8Pixels().ToArray();
        int changedPixels = CountChangedPixels(frame1, frame2);
        Assert.True(changedPixels > 0, "Expected updating R3 ReactiveProperty<string> to visibly change rendered RGBA8 pixels.");

        // Forward pointer press/release through SurfaceCompositor onto the Avalonia Button center.
        Point btnCenter = actionButton.TranslatePoint(new Point(actionButton.Bounds.Width * 0.5, actionButton.Bounds.Height * 0.5), surface.Window)
            ?? new Point(80, 80);
        Vector2 screenBtnPos = new(layer2D.PositionPx.X + (float)btnCenter.X, layer2D.PositionPx.Y + (float)btnCenter.Y);
        Assert.True(compositor.DispatchPointer2D(screenBtnPos, SurfacePointerEventKind.Move));
        Assert.True(compositor.DispatchPointer2D(screenBtnPos, SurfacePointerEventKind.Down));
        Assert.True(compositor.DispatchPointer2D(screenBtnPos, SurfacePointerEventKind.Up));
        Assert.Equal(1, buttonClicks);
        Assert.Equal("LAUNCHED #1", titleBlock.Text);
    }

    [Fact]
    public void AvaloniaSurface_SyncsToD3D12WarpTexture_WithCleanSkip_AndDirtyRectUpdateOnR3Change()
    {
        AvaloniaHeadlessRuntime.EnsureInitialized();

        using var labelText = new ReactiveProperty<string>("WARP READY");
        var textBlock = new TextBlock
        {
            FontSize = 24,
            Foreground = Brushes.White,
            Margin = new Thickness(12)
        };
        using IDisposable sub = labelText.Subscribe(v => textBlock.Text = v);

        var root = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(255, 20, 40, 80)),
            Child = textBlock
        };

        using var host = new AvaloniaSurfaceHost();
        AvaloniaSurface surface = host.CreateSurface(new SurfaceId(200), "avalonia-d3d12-warp", 256, 128, root);

        using var device = new D3D12RHIDevice(new D3D12RHIOptions
        {
            AdapterPreference = RHIAdapterPreference.Software,
            EnableDebugLayer = false,
            InitialWidth = 256,
            InitialHeight = 128
        });
        using var uploader = new SurfaceGpuUploader(device);

        // Frame 1: Skia rasterization -> initial D3D12 texture creation & full upload.
        surface.RenderFrame();
        RHITextureHandle tex = uploader.Sync(surface);
        Assert.True(tex.IsValid);
        Assert.Equal(1L, uploader.TotalRegionUploads);
        Assert.Equal(256L * 128 * 4, uploader.TotalUploadedBytes);

        byte[] gpuReadback1 = new byte[256 * 128 * 4];
        Assert.True(device.TryReadbackTexture2D(tex, gpuReadback1, out uint rw1, out uint rh1));
        Assert.Equal(256u, rw1);
        Assert.Equal(128u, rh1);
        Assert.True(surface.ReadRgba8Pixels().SequenceEqual(gpuReadback1));

        // Clean frame: Sync skips GPU upload completely.
        RHITextureHandle texClean = uploader.Sync(surface);
        Assert.Equal(tex, texClean);
        Assert.Equal(1L, uploader.TotalRegionUploads);

        // Mutate R3 state -> re-render Avalonia -> dirty-rect upload updates the existing D3D12 texture.
        labelText.Value = "UPDATED 42";
        surface.RenderFrame();
        RHITextureHandle texDirty = uploader.Sync(surface);
        Assert.Equal(tex, texDirty);
        Assert.Equal(2L, uploader.TotalRegionUploads);

        byte[] gpuReadback2 = new byte[256 * 128 * 4];
        Assert.True(device.TryReadbackTexture2D(tex, gpuReadback2, out uint rw2, out uint rh2));
        Assert.Equal(256u, rw2);
        Assert.Equal(128u, rh2);
        Assert.True(surface.ReadRgba8Pixels().SequenceEqual(gpuReadback2));
        Assert.True(CountChangedPixels(gpuReadback1, gpuReadback2) > 0);

        // Idle frames skip Skia rasterization completely (0 B GPU upload).
        long renderedBefore = surface.RenderedFramesCount;
        long uploadsBefore = uploader.TotalRegionUploads;
        Assert.False(surface.RenderFrame(force: false));
        Assert.False(surface.RenderFrame(force: false));
        Assert.Equal(renderedBefore, surface.RenderedFramesCount);
        Assert.True(surface.SkippedFramesCount >= 2);
        Assert.Equal(uploadsBefore, uploader.TotalRegionUploads);

        // Clean removal disposes the Avalonia surface.
        Assert.True(host.RemoveSurface(surface.Id));
        Assert.Empty(host.Surfaces);
    }

    [Fact]
    public void AvaloniaSurface_SupportsKeyboardTextInput_AndEnforcesUiThreadOwnership()
    {
        AvaloniaHeadlessRuntime.EnsureInitialized();

        var textBox = new TextBox
        {
            Width = 200,
            Height = 36,
            Text = string.Empty
        };

        using var host = new AvaloniaSurfaceHost();
        AvaloniaSurface surface = host.CreateSurface(new SurfaceId(201), "avalonia-input", 256, 128, textBox);
        Assert.Equal(SurfaceAlphaMode.Premultiplied, surface.AlphaMode);
        surface.RenderFrame();

        var compositor = new SurfaceCompositor();
        compositor.AddLayer(SurfaceLayer.CreateScreen2D(surface, new Vector2(0, 0), new Vector2(256, 128), zOrder: 0));

        // Focus surface & TextBox via compositor click, then send text input and Backspace key.
        Assert.True(compositor.DispatchPointer2D(new Vector2(64, 18), SurfacePointerEventKind.Down));
        Assert.True(compositor.DispatchPointer2D(new Vector2(64, 18), SurfacePointerEventKind.Up));
        textBox.Focus();

        Assert.True(compositor.DispatchTextInput(new SurfaceTextInputEvent("Aibou!")));
        Assert.Equal("Aibou!", textBox.Text);

        Assert.True(compositor.DispatchKey(new SurfaceKeyEvent(Aibou.Platform.KeyCode.Backspace, IsDown: true)));
        Assert.True(compositor.DispatchKey(new SurfaceKeyEvent(Aibou.Platform.KeyCode.Backspace, IsDown: false)));
        Assert.Equal("Aibou", textBox.Text);

        // Calling VerifyUiThread from a background thread must fail fast.
        Exception? bgException = null;
        var thread = new Thread(() =>
        {
            try
            {
                AvaloniaHeadlessRuntime.VerifyUiThread("BackgroundTest");
            }
            catch (Exception ex)
            {
                bgException = ex;
            }
        });
        thread.Start();
        thread.Join();
        Assert.IsType<InvalidOperationException>(bgException);
    }

    private static int CountNonTransparentPixels(ReadOnlySpan<byte> rgba)
    {
        int count = 0;
        for (int i = 3; i < rgba.Length; i += 4)
        {
            if (rgba[i] > 0)
            {
                count++;
            }
        }

        return count;
    }

    private static int CountChangedPixels(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        int changed = 0;
        for (int i = 0; i < a.Length; i += 4)
        {
            if (a[i] != b[i] || a[i + 1] != b[i + 1] || a[i + 2] != b[i + 2] || a[i + 3] != b[i + 3])
            {
                changed++;
            }
        }

        return changed;
    }
}
