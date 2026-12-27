using System.Runtime.InteropServices;
using Aibou.Content.Assets;
using Aibou.Rendering;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Shaders.BuiltIn;
using Aibou.Rendering.Shaders.Modules;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Xunit;

namespace Aibou.UnitTests;

public sealed class DeferredRenderingTests
{
    [Fact]
    public void DeferredLightingParameters_OverlaySharedRootConstants()
    {
        Assert.Equal(112, Marshal.SizeOf<DeferredLightingShader.Parameters>());
        Assert.Equal(0, (int)Marshal.OffsetOf<DeferredLightingShader.Parameters>(nameof(DeferredLightingShader.Parameters.InverseViewProjection)));
        Assert.Equal(64, (int)Marshal.OffsetOf<DeferredLightingShader.Parameters>(nameof(DeferredLightingShader.Parameters.Padding0)));
        Assert.Equal(80, (int)Marshal.OffsetOf<DeferredLightingShader.Parameters>(nameof(DeferredLightingShader.Parameters.Padding1)));
        Assert.Equal(96, (int)Marshal.OffsetOf<DeferredLightingShader.Parameters>(nameof(DeferredLightingShader.Parameters.NormalDepthIndex)));

        Assert.Equal(0, (int)Marshal.OffsetOf<BindingsModule.DrawConstants>(nameof(BindingsModule.DrawConstants.BaseColor)));
        Assert.Equal(16, (int)Marshal.OffsetOf<BindingsModule.DrawConstants>(nameof(BindingsModule.DrawConstants.EmissiveCutoff)));
        Assert.Equal(32, (int)Marshal.OffsetOf<BindingsModule.DrawConstants>(nameof(BindingsModule.DrawConstants.Surface)));
        Assert.Equal(48, (int)Marshal.OffsetOf<BindingsModule.DrawConstants>(nameof(BindingsModule.DrawConstants.Npr)));
        Assert.Equal(96, (int)Marshal.OffsetOf<BindingsModule.DrawConstants>(nameof(BindingsModule.DrawConstants.BaseTex)));
        Assert.Equal(100, (int)Marshal.OffsetOf<BindingsModule.DrawConstants>(nameof(BindingsModule.DrawConstants.NormalTex)));
        Assert.Equal(104, (int)Marshal.OffsetOf<BindingsModule.DrawConstants>(nameof(BindingsModule.DrawConstants.EmissiveTex)));
        Assert.Equal(108, (int)Marshal.OffsetOf<BindingsModule.DrawConstants>(nameof(BindingsModule.DrawConstants.MetalRoughTex)));
        Assert.Equal(28, Marshal.SizeOf<DeferredLightingShader.Parameters>() / sizeof(uint));
    }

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

    [Fact]
    public void StandardForwardAndDeferredMaterialVariantsCompileOffline()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            return;
        }

        string cache = Path.Combine(AppContext.BaseDirectory, "forward-deferred-shader-compile");
        try
        {
            using var device = new MaterialShaderTests.CountingFakeRhiDevice();
            var compiler = new RecordingCompiler(new DxcShaderCompiler(cacheDirectory: cache));
            var library = new ShaderLibrary(
                device, compiler, graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());
            ShaderAsset asset = Assert.IsType<ShaderAsset>(
                library.FindByName(ShaderLibrary.StandardTemplateName));

            foreach ((ShaderFeatureFlags Features, bool IsDeferred) variant in new[]
            {
                (ShaderFeatureFlags.StandardPbr, false),
                (ShaderFeatureFlags.StandardPbr | ShaderFeatureFlags.Deferred, true)
            })
            {
                var permutation = new ShaderPermutationKey(variant.Features, ShadingModelId.Pbr);
                var key = new ShaderVariantKey(
                    asset.Id, ShaderPassId.ForwardMain, ShaderStage.Pixel, permutation);
                Assert.NotEmpty(library.VariantCache.GetOrCompile(key));
                if (variant.IsDeferred)
                {
                    Assert.Contains("o.BaseMetal", compiler.LastSource, StringComparison.Ordinal);
                    Assert.Contains("o.ViewRoughness", compiler.LastSource, StringComparison.Ordinal);
                    Assert.Contains("o.Incident", compiler.LastSource, StringComparison.Ordinal);
                }
                else
                {
                    Assert.DoesNotContain("o.BaseMetal", compiler.LastSource, StringComparison.Ordinal);
                    Assert.DoesNotContain("o.ViewRoughness", compiler.LastSource, StringComparison.Ordinal);
                    Assert.DoesNotContain("o.Incident", compiler.LastSource, StringComparison.Ordinal);
                }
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

    private sealed class RecordingCompiler(IShaderCompiler inner) : IShaderCompiler
    {
        public string LastSource { get; private set; } = string.Empty;

        public ShaderCompileResult Compile(ShaderCompileRequest request)
        {
            LastSource = request.Source;
            return inner.Compile(request);
        }
    }
}
