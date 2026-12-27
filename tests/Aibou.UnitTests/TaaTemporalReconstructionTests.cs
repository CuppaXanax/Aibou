using System.Numerics;
using Aibou.Rendering;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Shaders.Modules;
using Aibou.Rendering.Passes;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Vulkan;
using Aibou.Shaders;
using Xunit;

namespace Aibou.UnitTests;

public sealed class TaaTemporalReconstructionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResolveCompilesOfflineForDxilAndSpirv(bool spirv)
    {
        if (!spirv && !OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            throw Xunit.Sdk.SkipException.ForSkip("DXIL compilation requires Windows 10.");
        }

        string cache = Path.Combine(AppContext.BaseDirectory, $"taa-{Guid.NewGuid():N}");
        try
        {
            IShaderCompiler compiler = spirv
                ? new SpirvDxcShaderCompiler(cacheDirectory: cache)
                : new DxcShaderCompiler(cacheDirectory: cache);
            var (vs, ps) = RendererBuiltInShaderRequests.CompileEffect(
                RendererPassPlan.RendererPassFlags.Taa, RHIShaderTarget.Hlsl6_6, compiler);
            Assert.NotEmpty(vs.Bytecode);
            Assert.NotEmpty(ps.Bytecode);
        }
        catch (FileNotFoundException exception)
        {
            throw Xunit.Sdk.SkipException.ForSkip(exception.Message);
        }
        finally
        {
            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData(CameraProjectionType.Perspective)]
    [InlineData(CameraProjectionType.Orthographic)]
    public void RasterUvTracksActualProjectionAtInternalResolution(CameraProjectionType projection)
    {
        var camera = CameraState.CreateDefault(480, 270);
        camera.ProjectionType = projection;
        camera.ProjectionJitterPixels = new Vector2(0.375f, -0.25f);
        camera.UpdateMatrices(1, true);
        var point = new Vector4(camera.Target, 1f);
        Vector4 stable = Vector4.Transform(point, camera.UnjitteredViewProjectionMatrix);
        Vector4 jittered = Vector4.Transform(point, camera.ViewProjectionMatrix);
        Float2 display = new(0.5f + stable.X / stable.W * 0.5f, 0.5f - stable.Y / stable.W * 0.5f);
        Float2 raster = TaaTemporalReconstruction.RasterUv(display,
            new Float2(camera.JitterOffset.X, camera.JitterOffset.Y));
        Assert.Equal(0.5f + jittered.X / jittered.W * 0.5f, raster.x, 5);
        Assert.Equal(0.5f - jittered.Y / jittered.W * 0.5f, raster.y, 5);
    }

    [Fact]
    public void MotionReprojectsToPreviousStableDisplayPositionAcrossJitterPhases()
    {
        var camera = CameraState.CreateDefault(640, 360);
        camera.UpdateMatrices(2, true);
        var previous = new Vector4(camera.Target, 1f);
        var current = previous + new Vector4(0.4f, -0.25f, 0f, 0f);
        camera.UpdateMatrices(3, true);
        static Float2 HalfNdc(Vector4 point, Matrix4x4 matrix)
        {
            Vector4 clip = Vector4.Transform(point, matrix);
            return new Float2(clip.X / clip.W, clip.Y / clip.W) * 0.5f;
        }
        Float2 raw = HalfNdc(current, camera.ViewProjectionMatrix) -
            HalfNdc(previous, camera.PreviousViewProjectionMatrix);
        Vector2 delta = camera.JitterOffset - camera.PreviousJitterOffset;
        Float2 motion = TaaTemporalReconstruction.DisplayMotion(raw, new Float2(delta.X, delta.Y));
        Float2 stable = HalfNdc(current, camera.UnjitteredViewProjectionMatrix) -
            HalfNdc(previous, camera.PreviousUnjitteredViewProjectionMatrix);
        Assert.Equal(stable.x, motion.x, 5);
        Assert.Equal(-stable.y, motion.y, 5);
    }

    [Fact]
    public void ReconstructionInterpolatesTexelCentersAndHasStableSupportAcrossPhases()
    {
        for (int step = -32; step <= 32; step++)
        {
            float phase = step / 64f;
            float left = TaaTemporalReconstruction.ReconstructionWeight(-1f - phase);
            float center = TaaTemporalReconstruction.ReconstructionWeight(-phase);
            float right = TaaTemporalReconstruction.ReconstructionWeight(1f - phase);
            float sum = left + center + right;
            Assert.InRange(sum, 0.9f, 1.3f);
            Assert.InRange(MathF.Abs((right - left) / sum - phase), 0f, 0.06f);
            if (step == 0)
            {
                Assert.Equal(1f, center / sum);
            }
        }
    }

    [Fact]
    public void EqualLuminanceColorSwapIsReactiveAndSharpeningIsBounded()
    {
        Assert.Equal(1f, TaaTemporalReconstruction.ReactiveResponse(
            new Float3(1f, 0f, 0f), new Float3(0f, 0.2126f / 0.7152f, 0f), 0f, 0f, 4f, 0.08f));
        Float3 result = TaaTemporalReconstruction.Sharpen(new Float3(0.8f, 0.2f, 0.6f),
            new Float3(0.5f), new Float3(0f), new Float3(1f), 1f);
        Assert.Equal(1f, result.x);
        Assert.Equal(0f, result.y);
        Assert.Equal(0.7f, result.z, 5);
    }

    [Fact]
    public void HistoryRequiresMatchingRasterOutputTextureAndCameraContinuity()
    {
        var previous = new TaaPass.HistoryState(640, 360, 1280, 720, 1, 10, new RHITextureHandle(5));
        var current = previous with { Frame = 11 };
        var camera = CameraState.CreateDefault();
        camera.UpdateMatrices(10, true);
        camera.UpdateMatrices(11, true);
        Assert.True(current.CanReuse(previous, camera.HistorySeededThisUpdate));
        Assert.False(current.CanReuse(previous with { RenderWidth = 800 }, false));
        Assert.False(current.CanReuse(previous with { OutputHeight = 1080 }, false));
        Assert.False(current.CanReuse(previous with { Texture = new RHITextureHandle(8) }, false));
        camera.ResetHistory();
        camera.UpdateMatrices(12, true);
        Assert.False(current.CanReuse(previous, camera.HistorySeededThisUpdate));
    }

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
