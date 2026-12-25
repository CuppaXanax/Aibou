using System.Numerics;
using Aibou.Rendering;
using Aibou.Rendering.Dispatch;
using Xunit;

namespace Aibou.UnitTests;

public sealed class RenderFrameHistoryTests
{
    [Fact]
    public void FrameTimeHistory_UsesCurrentTimeUntilAValidPriorFrameExists()
    {
        var history = new FrameTimeHistory();

        FrameTimeSample first = history.BeginFrame(0, 1.25, resetVersion: 0);
        Assert.False(first.HasHistory);
        Assert.Equal(1.25f, first.CurrentSeconds);
        Assert.Equal(first.CurrentSeconds, first.PreviousSeconds);
        history.CommitRenderedFrame(resetVersion: 0);

        FrameTimeSample next = history.BeginFrame(1, 1.5, resetVersion: 0);
        Assert.True(next.HasHistory);
        Assert.Equal(1.5f, next.CurrentSeconds);
        Assert.Equal(1.25f, next.PreviousSeconds);
    }

    [Fact]
    public void FrameTimeHistory_MissingOrInvalidTimeDoesNotProduceDeformationDelta()
    {
        var history = new FrameTimeHistory();

        FrameTimeSample first = history.BeginFrame(0, double.NaN, resetVersion: 0);

        Assert.False(first.HasHistory);
        Assert.Equal(first.CurrentSeconds, first.PreviousSeconds);
        Assert.Equal(0f, first.CurrentSeconds);
    }

    [Fact]
    public void FrameObjectUploader_BuildFrameParameterVectors_TransportsTimeNoMotionAndClusterFlag()
    {
        var time = new FrameTimeSample(4f, 3f, HasHistory: true);
        (Vector4 localLights, Vector4 frameOptions) =
            FrameObjectUploader.BuildFrameParameterVectors(new Vector4(7f, 0f, 99f, 1f), in time);

        Assert.Equal(new Vector4(7f, 0f, 4f, 3f), localLights);
        Assert.Equal(new Vector4(1f, 0f, 0f, 0f), frameOptions);

        var noMotion = new FrameTimeSample(5f, 4f, HasHistory: true);
        (localLights, frameOptions) =
            FrameObjectUploader.BuildFrameParameterVectors(new Vector4(7f, 1f, 0f, 1f), in noMotion);
        Assert.Equal(1f, localLights.Y);
        Assert.Equal(new Vector2(5f, 4f), new Vector2(localLights.Z, localLights.W));
        Assert.Equal(1f, frameOptions.X);

        var firstFrame = new FrameTimeSample(4f, 4f, HasHistory: false);
        (localLights, frameOptions) =
            FrameObjectUploader.BuildFrameParameterVectors(new Vector4(7f, 0f, 99f, 0f), in firstFrame);
        Assert.Equal(1f, localLights.Y);
        Assert.Equal(localLights.Z, localLights.W);
        Assert.Equal(Vector4.Zero, frameOptions);
    }

    [Theory]
    [InlineData(0, 1, 0, 2.0, 1)]
    [InlineData(0, 0, 0, 2.0, 0)]
    [InlineData(1, 2, 0, 0.5, 0)]
    public void FrameTimeHistory_ResetsForHistoryResetFrameRegressionOrTimeRegression(
        ulong committedFrame, ulong nextFrame, uint nextResetVersion, double nextTime, uint committedResetVersion)
    {
        var history = new FrameTimeHistory();
        history.BeginFrame(committedFrame, 1.0, committedResetVersion);
        history.CommitRenderedFrame(committedResetVersion);

        FrameTimeSample reset = history.BeginFrame(nextFrame, nextTime, nextResetVersion);

        Assert.False(reset.HasHistory);
        Assert.Equal(reset.CurrentSeconds, reset.PreviousSeconds);
    }

    [Fact]
    public void RenderScene_TracksRenderedTransformsAndInvalidatesNewTeleportedAndResetInstances()
    {
        var scene = new RenderScene(maxInstances: 1);
        uint instanceId = scene.AddInstance(default, default, Matrix4x4.CreateTranslation(1f, 0f, 0f));
        Assert.True(scene.TryGetInstance(instanceId, out RenderInstance instance));
        Assert.False(instance.HasMotionHistory);

        scene.UpdateTransform(instanceId, Matrix4x4.CreateTranslation(2f, 0f, 0f));
        Assert.True(scene.TryGetInstance(instanceId, out instance));
        Assert.Equal(1f, instance.PreviousWorldMatrix.Translation.X);
        Assert.False(instance.HasMotionHistory);

        scene.CommitRenderedMotionHistory();
        scene.UpdateTransform(instanceId, Matrix4x4.CreateTranslation(3f, 0f, 0f));
        scene.UpdateTransform(instanceId, Matrix4x4.CreateTranslation(4f, 0f, 0f));
        Assert.True(scene.TryGetInstance(instanceId, out instance));
        Assert.True(instance.HasMotionHistory);
        Assert.Equal(2f, instance.PreviousWorldMatrix.Translation.X);

        scene.TeleportInstance(instanceId, Matrix4x4.CreateTranslation(10f, 0f, 0f));
        scene.UpdateTransform(instanceId, Matrix4x4.CreateTranslation(11f, 0f, 0f));
        Assert.True(scene.TryGetInstance(instanceId, out instance));
        Assert.False(instance.HasMotionHistory);
        Assert.Equal(10f, instance.PreviousWorldMatrix.Translation.X);

        uint resetVersion = scene.MotionHistoryResetVersion;
        scene.ResetMotionHistory();
        Assert.True(scene.TryGetInstance(instanceId, out instance));
        Assert.False(instance.HasMotionHistory);
        Assert.Equal(instance.WorldMatrix, instance.PreviousWorldMatrix);
        Assert.Equal(resetVersion + 1, scene.MotionHistoryResetVersion);
    }
}
