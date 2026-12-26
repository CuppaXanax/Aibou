using Aibou.Rendering;
using Xunit;

namespace Aibou.UnitTests;

public sealed class DynamicResolutionControllerTests
{
    [Fact]
    public void ResetStartsAtMaximumScaleAndPreservesAspectRatio()
    {
        var controller = CreateController();

        DynamicResolutionController.State state = controller.Reset(1920, 1080);

        Assert.Equal(1920u, state.Width);
        Assert.Equal(1080u, state.Height);
        Assert.Equal(1.0, state.Scale);
        Assert.True(state.Changed);
        Assert.False(controller.Update(16, 1920, 1080).Changed);
    }

    [Fact]
    public void DownscaleRequiresSustainedOverBudgetFrames()
    {
        var controller = CreateController();
        controller.Reset(1600, 900);

        Assert.False(controller.Update(18, 1600, 900).Changed);
        Assert.False(controller.Update(18, 1600, 900).Changed);
        DynamicResolutionController.State reduced = controller.Update(18, 1600, 900);

        Assert.Equal(0.9, reduced.Scale, precision: 10);
        Assert.Equal(1440u, reduced.Width);
        Assert.Equal(810u, reduced.Height);
        Assert.True(reduced.Changed);
    }

    [Fact]
    public void DeadBandAndInvalidSamplesClearHysteresisWithoutChangingResolution()
    {
        var controller = CreateController();
        controller.Reset(1600, 900);

        controller.Update(18, 1600, 900);
        controller.Update(16, 1600, 900);
        controller.Update(18, 1600, 900);
        controller.Update(18, 1600, 900);
        controller.Update(double.NaN, 1600, 900);
        DynamicResolutionController.State state = controller.Update(18, 1600, 900);

        Assert.Equal(1.0, state.Scale);
        Assert.False(state.Changed);
    }

    [Fact]
    public void RecoveryIsSlowerAndAdvancesOneScaleStepAtATime()
    {
        var controller = CreateController();
        controller.Reset(1600, 900);
        for (int i = 0; i < 6; i++)
        {
            controller.Update(18, 1600, 900);
        }
        Assert.Equal(0.8, controller.Current.Scale, precision: 10);

        for (int i = 0; i < 3; i++)
        {
            Assert.False(controller.Update(12, 1600, 900).Changed);
        }
        DynamicResolutionController.State recovered = controller.Update(12, 1600, 900);

        Assert.Equal(0.9, recovered.Scale, precision: 10);
        Assert.True(recovered.Changed);
        for (int i = 0; i < 4; i++)
        {
            controller.Update(12, 1600, 900);
        }
        Assert.Equal(1.0, controller.Current.Scale, precision: 10);
        Assert.Equal(1600u, controller.Current.Width);
        Assert.Equal(900u, controller.Current.Height);
    }

    [Fact]
    public void ResolutionIsBoundedAndResizePreservesCurrentScale()
    {
        var controller = CreateController(minimumScale: 0.6, maximumScale: 1.0, scaleStep: 0.1);
        controller.Reset(3, 1);
        for (int i = 0; i < 20; i++)
        {
            controller.Update(18, 3, 1);
        }

        Assert.Equal(0.6, controller.Current.Scale, precision: 10);
        Assert.InRange(controller.Current.Width, 1u, 3u);
        Assert.Equal(1u, controller.Current.Height);

        DynamicResolutionController.State resized = controller.Update(18, 1920, 1080);
        Assert.Equal(0.6, resized.Scale, precision: 10);
        Assert.Equal(1152u, resized.Width);
        Assert.Equal(648u, resized.Height);
        Assert.True(resized.Changed);
        Assert.Equal(0.6, controller.Update(18, 1920, 1080).Scale, precision: 10);
    }

    [Fact]
    public void ResetRestoresMaximumScaleAndClearsPendingSamples()
    {
        var controller = CreateController();
        controller.Reset(1600, 900);
        controller.Update(18, 1600, 900);
        controller.Update(18, 1600, 900);

        DynamicResolutionController.State reset = controller.Reset(1280, 720);
        Assert.Equal(1.0, reset.Scale);
        Assert.Equal(1280u, reset.Width);
        Assert.Equal(720u, reset.Height);

        controller.Update(18, 1280, 720);
        Assert.Equal(1.0, controller.Current.Scale);
    }

    [Fact]
    public void RecoveryNeverExceedsTheQualityResolutionCeiling()
    {
        var controller = CreateController(minimumScale: 0.5, maximumScale: 0.8, scaleStep: 0.1);
        controller.Reset(1600, 900);

        Assert.Equal(1280u, controller.Current.Width);
        Assert.Equal(720u, controller.Current.Height);
        for (int i = 0; i < 40; i++)
        {
            controller.Update(12, 1600, 900);
        }

        Assert.Equal(0.8, controller.Current.Scale, precision: 10);
        Assert.Equal(1280u, controller.Current.Width);
        Assert.Equal(720u, controller.Current.Height);
    }

    [Fact]
    public void UpdateRequiresResetAndRejectsZeroOutputDimensions()
    {
        var controller = CreateController();

        Assert.Throws<InvalidOperationException>(() => controller.Update(16, 100, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => controller.Reset(0, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => controller.Reset(100, 0));
    }

    private static DynamicResolutionController CreateController(
        double minimumScale = 0.5,
        double maximumScale = 1.0,
        double scaleStep = 0.1)
    {
        return new DynamicResolutionController(
            targetFrameTimeMilliseconds: 16,
            minimumScale: minimumScale,
            maximumScale: maximumScale,
            scaleStep: scaleStep,
            framesToDownscale: 3,
            framesToRecover: 4,
            downscaleThreshold: 1.05,
            recoveryThreshold: 0.85);
    }
}
