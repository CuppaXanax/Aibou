using System.Drawing;
using System.Numerics;
using Aibou.Rendering;
using Xunit;

namespace Aibou.UnitTests;

public sealed class ScreenViewTests
{
    [Theory]
    [InlineData(SplitScreenLayout.Single, 1)]
    [InlineData(SplitScreenLayout.TwoHorizontal, 2)]
    [InlineData(SplitScreenLayout.TwoVertical, 2)]
    [InlineData(SplitScreenLayout.ThreeTopWide, 3)]
    [InlineData(SplitScreenLayout.Four, 4)]
    public void LayoutViewports_TileOddBackBufferWithoutGaps(SplitScreenLayout layout, int count)
    {
        var views = new ScreenViewCollection();
        for (int i = 0; i < count; i++)
        {
            views.Add(CameraState.CreateDefault(), SplitScreenLayouts.GetViewport(layout, i));
        }

        Rectangle[] rects = views.Select(static view => view.GetPixelRect(1279, 719)).ToArray();
        Assert.Equal(count, rects.Length);
        Assert.All(rects, static rect => Assert.True(rect.Width > 0 && rect.Height > 0));

        if (layout == SplitScreenLayout.TwoHorizontal)
        {
            Assert.Equal(rects[0].Right, rects[1].Left);
            Assert.Equal(1279, rects[1].Right);
        }
        else if (layout == SplitScreenLayout.TwoVertical)
        {
            Assert.Equal(rects[0].Bottom, rects[1].Top);
            Assert.Equal(719, rects[1].Bottom);
        }
        else if (layout == SplitScreenLayout.Four)
        {
            Assert.Equal(rects[0].Right, rects[1].Left);
            Assert.Equal(rects[0].Bottom, rects[2].Top);
            Assert.Equal(rects[2].Right, rects[3].Left);
            Assert.Equal(rects[1].Bottom, rects[3].Top);
        }
        else if (layout == SplitScreenLayout.ThreeTopWide)
        {
            Assert.Equal(rects[0].Bottom, rects[1].Top);
            Assert.Equal(rects[1].Top, rects[2].Top);
            Assert.Equal(rects[1].Right, rects[2].Left);
            Assert.Equal(rects[0].Right, rects[2].Right);
            Assert.Equal(rects[1].Bottom, rects[2].Bottom);
        }
    }

    [Fact]
    public void ScreenViews_ValidateLimitAndViewportOnMutation()
    {
        var views = new ScreenViewCollection();
        for (int i = 0; i < ScreenViewCollection.MaxViews; i++)
        {
            views.Add(CameraState.CreateDefault(), new RectangleF(i * 0.25f, 0f, 0.25f, 1f));
        }

        Assert.Throws<InvalidOperationException>(() =>
            views.Add(CameraState.CreateDefault(), new RectangleF(0f, 0f, 1f, 1f)));
        Assert.Throws<ArgumentOutOfRangeException>(() => views[0].Viewport = new RectangleF(0.9f, 0f, 0.2f, 1f));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ScreenViewCollection().Add(CameraState.CreateDefault(), RectangleF.Empty));
    }

    [Fact]
    public void HitTest_UsesTopmostEnabledViewAndNormalizedCoordinates()
    {
        var views = new ScreenViewCollection();
        ScreenView left = views.Add(CameraState.CreateDefault(), new RectangleF(0f, 0f, 0.5f, 1f));
        ScreenView overlap = views.Add(CameraState.CreateDefault(), new RectangleF(0.25f, 0f, 0.5f, 1f));

        Assert.Same(left, views.HitTest(new Vector2(50f, 100f), 400, 200));
        Assert.Same(overlap, views.HitTest(new Vector2(150f, 100f), 400, 200));
        Assert.Equal(new Vector2(0.5f, 0.5f), overlap.ToViewNormalized(new Vector2(200f, 100f), 400, 200));
        overlap.Enabled = false;
        Assert.Same(left, views.HitTest(new Vector2(150f, 100f), 400, 200));
    }
}
