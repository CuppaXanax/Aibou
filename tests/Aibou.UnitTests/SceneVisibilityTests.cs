using Aibou.Rendering;
using Aibou.Rendering.Dispatch;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Shaders.Passes;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Vulkan;
using Aibou.Shaders;
using Xunit;

namespace Aibou.UnitTests;

public sealed class SceneVisibilityTests
{
    [Fact]
    public void AutomaticVisibilityRequiresAmortizedPyramidAndIndirectSubmission()
    {
        Assert.False(FrameObjectUploader.ShouldCullOnGpu(1, 1));
        Assert.False(FrameObjectUploader.ShouldCullOnGpu(8192, 1024));
        Assert.True(FrameObjectUploader.ShouldCullOnGpu(2048, 2));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 65)]
    [InlineData(67, 35)]
    [InlineData(64, 32)]
    [InlineData(1920, 1080)]
    public void FusedPyramidMatchesEveryConservativeDepth(int width, int height)
    {
        var random = new Random(419);
        var pixels = new float[width * height];
        for (int i = 0; i < pixels.Length; i++)
        {
            pixels[i] = random.NextSingle();
        }
        pixels[^1] = 1f;
        var expected = new List<uint>();
        var dispatches = new List<SceneVisibilityShader.HiZConstants>();
        var source = pixels;
        int previousOffset = 0;
        int level = 0;
        SceneVisibilityShader.DepthTexture = new GpuTexture2D<float>(pixels, width, height);
        do
        {
            int w = (width + 1) / 2;
            int h = (height + 1) / 2;
            if (level % 2 == 0)
            {
                dispatches.Add(new SceneVisibilityShader.HiZConstants
                {
                    Width = (uint)w, Height = (uint)h,
                    SourceWidth = (uint)width, SourceHeight = (uint)height,
                    SourceOffset = (uint)previousOffset, DestinationOffset = (uint)expected.Count,
                    LevelZero = level == 0 ? 1u : 0u
                });
            }
            previousOffset = expected.Count;
            var next = new float[w * h];
            for (int i = 0; i < source.Length; i++)
            {
                int parent = (i / width / 2) * w + (i % width / 2);
                next[parent] = Math.Max(next[parent], source[i]);
            }
            expected.AddRange(next.Select(BitConverter.SingleToUInt32Bits));
            source = next;
            width = w;
            height = h;
            level++;
        } while (width > 1 || height > 1);

        var actual = new uint[expected.Count];
        SceneVisibilityShader.HiZDestination = new GpuRwStructuredBuffer<uint>(actual);
        try
        {
            foreach (var mip in dispatches)
            {
                SceneVisibilityShader.HiZ = mip;
                for (uint y = 0; y < (mip.Height + 15) / 16 * 8; y++)
                {
                    for (uint x = 0; x < (mip.Width + 15) / 16 * 8; x++)
                    {
                        SceneVisibilityShader.BuildHiZCS(new UInt3(x, y, 0));
                    }
                }
            }
            Assert.Equal(expected, actual);
        }
        finally
        {
            SceneVisibilityShader.HiZ = default;
            SceneVisibilityShader.DepthTexture = default;
            SceneVisibilityShader.HiZDestination = default;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void VisibilityCompilesOffline(bool spirv)
    {
        var options = new RendererOptions { UseDefault3DPasses = true, EnableDepthPrePass = true };
        var tier = new RendererShaderTier("desktop", meshShaders: false, rayTracing: false,
            shaderModel66: true, bindlessResources: true);
        var cache = Directory.CreateTempSubdirectory("aibou-hiz-");
        try
        {
            IShaderCompiler compiler;
            try
            {
                if (spirv)
                {
                    compiler = new SpirvDxcShaderCompiler(cacheDirectory: cache.FullName);
                }
                else if (OperatingSystem.IsWindowsVersionAtLeast(10))
                {
                    compiler = new DxcShaderCompiler(cacheDirectory: cache.FullName);
                }
                else
                {
                    throw Xunit.Sdk.SkipException.ForSkip("Offline DXIL validation requires Windows 10 or later.");
                }
            }
            catch (FileNotFoundException exception)
            {
                throw Xunit.Sdk.SkipException.ForSkip(exception.Message);
            }
            var requests = RendererBuiltInShaderRequests.ForRenderer(options, tier, RHIShaderTarget.Hlsl6_6);
            foreach (string entry in new[] { "BuildHiZCS", "CullDrawsCS" })
            {
                Assert.NotEmpty(compiler.Compile(requests.Single(r => r.EntryPoint == entry)).Bytecode);
            }
        }
        finally
        {
            cache.Delete(recursive: true);
        }
    }
}
