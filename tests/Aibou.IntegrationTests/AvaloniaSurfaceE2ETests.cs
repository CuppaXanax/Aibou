using System.Numerics;
using Aibou.Plugin.Avalonia;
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
