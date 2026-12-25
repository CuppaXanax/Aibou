using Aibou.Rendering.Shaders.Modules;
using Aibou.Rendering.Passes;
using Aibou.Shaders;
using Xunit;

namespace Aibou.UnitTests;

public sealed class TaaTemporalReconstructionTests
{
    [Fact]
    public void ReactiveResponse_FavorsCurrentColorAndMovingHighContrastEdges()
    {
        float staticResponse = TaaTemporalReconstruction.ReactiveResponse(
            new Float3(1.0f), new Float3(1.0f), neighborhoodContrast: 3.0f,
            motionPixels: 0.0f, reactiveScale: 4.0f, animatedEdgeScale: 0.08f);
        float changedColor = TaaTemporalReconstruction.ReactiveResponse(
            new Float3(4.0f), new Float3(0.2f), neighborhoodContrast: 0.0f,
            motionPixels: 0.0f, reactiveScale: 4.0f, animatedEdgeScale: 0.08f);
        float movingEdge = TaaTemporalReconstruction.ReactiveResponse(
            new Float3(1.0f), new Float3(1.0f), neighborhoodContrast: 3.0f,
            motionPixels: 4.0f, reactiveScale: 4.0f, animatedEdgeScale: 0.08f);

        Assert.Equal(0.0f, staticResponse);
        Assert.True(changedColor > 0.9f);
        Assert.True(movingEdge > staticResponse);
    }

    [Fact]
    public void DepthConfidence_RejectsSkyMismatchAndLargeDisocclusion()
    {
        Assert.Equal(1.0f, TaaTemporalReconstruction.DepthConfidence(0.0f, 0.0f, 0.025f));
        Assert.Equal(0.0f, TaaTemporalReconstruction.DepthConfidence(0.0f, 3.0f, 0.025f));
        Assert.Equal(0.0f, TaaTemporalReconstruction.DepthConfidence(2.0f, 8.0f, 0.025f));
        Assert.InRange(TaaTemporalReconstruction.DepthConfidence(2.0f, 2.02f, 0.025f), 0.0f, 1.0f);
    }

    [Fact]
    public void ComputeHistoryWeight_RejectsReactiveOrDepthInvalidHistory()
    {
        Assert.Equal(0.0f, TaaTemporalReconstruction.ComputeHistoryWeight(0.9f, 1.0f, 1.0f));
        Assert.Equal(0.0f, TaaTemporalReconstruction.ComputeHistoryWeight(0.9f, 0.0f, 0.0f));
        Assert.Equal(0.97f, TaaTemporalReconstruction.ComputeHistoryWeight(1.0f, 0.0f, 1.0f));
    }

    [Fact]
    public void IsHistoryContinuous_RejectsCutsAndFrameGaps()
    {
        Assert.True(TaaPass.IsHistoryContinuous(true, 7, 7, 10, 11));
        Assert.False(TaaPass.IsHistoryContinuous(true, 7, 8, 10, 11));
        Assert.False(TaaPass.IsHistoryContinuous(true, 7, 7, 10, 12));
        Assert.False(TaaPass.IsHistoryContinuous(false, 7, 7, 10, 11));
    }
}
