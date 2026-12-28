using Aibou.Rendering.Shaders;
using Aibou.Rendering.PathTracing.Shaders.Modules;
using Aibou.Rendering.Shaders.Modules;
using Aibou.Shaders;
using Xunit;

namespace Aibou.UnitTests;

public sealed class DynamicLightingFilterTests
{
    [Fact]
    public void StationaryHitsKeepHistoryWhileMovingHitsAdaptToProjectedMotion()
    {
        var hit = new Float3(2, 1, 5);
        var previous = hit + new Float3(0.01f, 0, 0);
        float stationary = PathSurfaceModule.HistoryLimit(hit, hit, 5, 0.8f, false);
        float near = PathSurfaceModule.HistoryLimit(hit, previous, 5, 0.8f, false);
        float far = PathSurfaceModule.HistoryLimit(hit, previous, 50, 0.8f, false);
        Assert.True(near < far && far < stationary);
        Assert.True(stationary > PathSurfaceModule.HistoryLimit(hit, hit, 5, 0.05f, false));
    }

    [Fact]
    public void WiderPassesReduceNoiseWithoutCrossingDepthEdgesOrOverwritingRasterPixels()
    {
        const int size = 32;
        var pixels = new Float4[size * size];
        var guides = new Float4[pixels.Length];
        var geometry = new Float4[pixels.Length];
        var random = new Random(42);
        for (int i = 0; i < pixels.Length; i++)
        {
            int x = i % size;
            float value = x < 16 ? 0.5f + 0.4f * (random.NextSingle() - 0.5f) : 0.8f;
            pixels[i] = new Float4(value, value, value, 8);
            guides[i] = new Float4(0, 0, 1, x < 16 ? 2 : 8);
            geometry[i] = new Float4(0, 0, 0, x < 16 ? 1 : 2);
        }
        pixels[0] = default;
        geometry[0] = new Float4(0, 0, 0, -1);
        try
        {
            GiDenoiseShader.NormalDepth = new(guides, size, size);
            GiDenoiseShader.HistoryGeometry = new(geometry, size, size);
            float error = Error(pixels);
            for (uint step = 1; step <= 4; step *= 2)
            {
                var output = new Float4[pixels.Length];
                output[0] = new Float4(9);
                GiDenoiseShader.Constants = new() { Width = size, Height = size, StepSize = step };
                GiDenoiseShader.Input = new(pixels, size, size);
                GiDenoiseShader.Output = new(output, size);
                for (uint i = 0; i < pixels.Length; i++)
                {
                    GiDenoiseShader.GiDenoiseCS(new UInt3(i % size, i / size, 0));
                }
                Assert.Equal(step == 4 ? 9f : 0f, output[0].x);
                Assert.Equal(0.8f, output[16].x, 5);
                float filtered = Error(output);
                Assert.True(filtered < error, $"Step {step}: {filtered} vs {error}");
                pixels = output;
                error = filtered;
            }

        }
        finally
        {
            GiDenoiseShader.Input = default;
            GiDenoiseShader.Output = default;
            GiDenoiseShader.NormalDepth = default;
            GiDenoiseShader.HistoryGeometry = default;
            GiDenoiseShader.Constants = default;
        }

        static float Error(Float4[] data) => data.Where((_, i) => i > 0 && i % size < 16)
            .Sum(p => (p.x - 0.5f) * (p.x - 0.5f));
    }

    [Fact]
    public void HybridAtrousFinalPassClearsInvalidScratchInsteadOfReusingOldRadiance()
    {
        Float4[] output = [new Float4(9)];
        try
        {
            GiDenoiseShader.Constants = new()
            {
                Width = 1,
                Height = 1,
                StepSize = 4,
                GeometryHasDepth = 1
            };
            GiDenoiseShader.Input = new(new Float4[1], 1, 1);
            GiDenoiseShader.Output = new(output, 1);
            GiDenoiseShader.GiDenoiseCS(new UInt3(0, 0, 0));
            Assert.Equal(default, output[0]);
        }
        finally
        {
            GiDenoiseShader.Constants = default;
            GiDenoiseShader.Input = default;
            GiDenoiseShader.Output = default;
        }
    }
}
