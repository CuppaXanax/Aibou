using Aibou.Rendering.Shaders.Modules;
using Aibou.Shaders;
using Xunit;

namespace Aibou.UnitTests;

public sealed class AtmosphereHistoryTests
{
    [Fact]
    public void PreviousUv_ReprojectsWorldPositionUsingPreviousCameraTransform()
    {
        Float3 position = new(0.0f, 0.0f, 2.0f);
        Float4 row1 = new(0.0f, 1.0f, 0.0f, 0.0f);
        Float4 row3 = new(0.0f, 0.0f, 1.0f, 0.0f);

        Float2 centered = AtmosphereHistory.PreviousUv(
            position,
            new Float4(1.0f, 0.0f, 0.0f, 0.0f),
            row1,
            row3);
        Float2 cameraMoved = AtmosphereHistory.PreviousUv(
            position,
            new Float4(1.0f, 0.0f, 0.0f, -1.0f),
            row1,
            row3);

        Assert.Equal(0.5f, centered.x, 5);
        Assert.Equal(0.5f, centered.y, 5);
        Assert.Equal(0.25f, cameraMoved.x, 5);
        Assert.Equal(0.5f, cameraMoved.y, 5);
    }

    [Fact]
    public void PreviousUv_ReturnsInvalidCoordinateForPointsBehindPreviousCamera()
    {
        Float2 uv = AtmosphereHistory.PreviousUv(
            new Float3(0.0f, 0.0f, -1.0f),
            new Float4(1.0f, 0.0f, 0.0f, 0.0f),
            new Float4(0.0f, 1.0f, 0.0f, 0.0f),
            new Float4(0.0f, 0.0f, 1.0f, 0.0f));

        Assert.Equal(-1.0f, uv.x);
        Assert.Equal(-1.0f, uv.y);
    }

    [Fact]
    public void Resolve_CameraCutDepthMismatchRejectsHistory()
    {
        Float4 current = new(2.0f, 1.0f, 0.5f, 3.0f);
        Float4 staleHistory = new(20.0f, 10.0f, 5.0f, 80.0f);

        Float4 result = AtmosphereHistory.Resolve(current, staleHistory, expectedDepth: 3.0f, historyWeight: 0.95f, reactivity: 0.0f);

        Assert.Equal(current, result);
    }

    [Fact]
    public void Resolve_DisocclusionAndSkyMismatchRejectHistory()
    {
        Float4 current = new(0.2f, 0.4f, 0.8f, 5.0f);
        Float4 disoccluded = new(8.0f, 8.0f, 8.0f, 5.5f);
        Float4 sky = new(1.0f, 1.0f, 1.0f, 0.0f);

        Assert.Equal(current, AtmosphereHistory.Resolve(current, disoccluded, expectedDepth: 5.0f, historyWeight: 0.9f, reactivity: 0.0f));
        Assert.Equal(current, AtmosphereHistory.Resolve(current, sky, expectedDepth: 5.0f, historyWeight: 0.9f, reactivity: 0.0f));
    }

    [Fact]
    public void Resolve_ReducesTemporalNoiseAndReactsImmediatelyToLightingChange()
    {
        float[] noise = [0.8f, 1.2f, 0.8f, 1.2f, 0.8f, 1.2f];
        Float4 history = new(noise[0], noise[0], noise[0], 4.0f);
        float rawVariance = 0.0f;
        float resolvedVariance = 0.0f;
        float resolvedMean = 0.0f;
        Float4[] outputs = new Float4[noise.Length];

        for (int i = 0; i < noise.Length; i++)
        {
            Float4 current = new(noise[i], noise[i], noise[i], 4.0f);
            outputs[i] = AtmosphereHistory.Resolve(current, history, expectedDepth: 4.0f, historyWeight: 0.85f, reactivity: 0.0f);
            history = outputs[i];
            resolvedMean += outputs[i].x;
        }

        resolvedMean /= noise.Length;
        float rawMean = 1.0f;
        for (int i = 0; i < noise.Length; i++)
        {
            rawVariance += (noise[i] - rawMean) * (noise[i] - rawMean);
            resolvedVariance += (outputs[i].x - resolvedMean) * (outputs[i].x - resolvedMean);
        }

        Float4 changedLight = AtmosphereHistory.Resolve(
            new Float4(8.0f, 8.0f, 8.0f, 4.0f),
            history,
            expectedDepth: 4.0f,
            historyWeight: 0.95f,
            reactivity: 1.0f);

        Assert.True(resolvedVariance < rawVariance);
        Assert.Equal(8.0f, changedLight.x, 5);
        Assert.Equal(4.0f, changedLight.w);
    }
}
