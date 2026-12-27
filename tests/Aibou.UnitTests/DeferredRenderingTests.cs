using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Xunit;

namespace Aibou.UnitTests;

public sealed class DeferredRenderingTests
{
    [Fact]
    public void DeferredLightingShadersCompileOffline()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            return;
        }

        string cache = Path.Combine(AppContext.BaseDirectory, "deferred-shader-compile");
        try
        {
            var compiler = new DxcShaderCompiler(cacheDirectory: cache);
            ShaderCompileRequest[][] variants =
            [
                RendererBuiltInShaderRequests.DeferredLighting(RhiShaderTarget.Hlsl6_6),
                RendererBuiltInShaderRequests.DeferredLighting(RhiShaderTarget.Hlsl6_6, simplePoints: true)
            ];
            foreach (ShaderCompileRequest request in variants.SelectMany(static requests => requests))
            {
                Assert.NotEmpty(compiler.Compile(request).Bytecode);
            }
        }
        finally
        {
            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, recursive: true);
            }
        }
    }
}
