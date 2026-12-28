using Aibou.Core.Hosting;
using Aibou.Core.Memory;
using Aibou.Rendering;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.Shaders.Graph;
using Aibou.RHI.WebGpu;
using Xunit;

namespace Aibou.UnitTests;

public sealed class RendererFeatureTests
{
    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "The registered feature transfers to and is disposed by the renderer.")]
    public void RegisteredFeatureReceivesRendererLifecycleAndShaderRequests()
    {
        var feature = new TestRendererFeature();
        var options = new RendererOptions { UseDefault3DPasses = false }.AddFeature(feature);
        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions
        {
            InitialWidth = 32,
            InitialHeight = 32,
            Bridge = new NullWebGpuBridge()
        });
        using var frameArena = new LinearArena(1024);
        var frameContext = new FrameContext(frameArena);
        using (var renderer = new RendererSubsystem(options, device))
        {
            Assert.Same(feature, renderer.GetFeature<TestRendererFeature>());
            Assert.True(renderer.TryGetFeature<IRendererFeature>(out var found));
            Assert.Same(feature, found);

            renderer.Initialize(new EmptyServiceProvider());
            Assert.Equal(1, feature.ConfigureCount);
            Assert.Contains(renderer.RenderGraphPasses, pass => pass.Name == "FeaturePass");

            renderer.Tick(frameContext);
            Assert.Equal(1, feature.BeforeFrameCount);
            Assert.Same(renderer, feature.Renderer);
            Assert.Same(renderer.Scene, feature.Scene);

            var requirements = RendererShaderRequirements.Create(
                options, new RendererShaderTier("test"), RHIShaderTarget.Hlsl6_6);
            Assert.Contains(requirements.BuiltInRequests, request => request.Name == "ThirdPartyFeatureShader");
            Assert.Equal(1, feature.ShaderRequestCount);
        }

        Assert.Equal(1, feature.DisposeCount);
    }

    private sealed class TestRendererFeature : IRendererFeature
    {
        public string Name => "TestRendererFeature";
        public int ConfigureCount { get; private set; }
        public int BeforeFrameCount { get; private set; }
        public int ShaderRequestCount { get; private set; }
        public int DisposeCount { get; private set; }
        public RendererSubsystem? Renderer { get; private set; }
        public RenderScene? Scene { get; private set; }

        public void ConfigurePasses(RendererFeaturePassContext context)
        {
            ConfigureCount++;
            context.AddPass(new FeaturePass());
        }

        public void OnBeforeFrame(RendererSubsystem renderer, RenderScene scene, ulong frameIndex)
        {
            BeforeFrameCount++;
            Renderer = renderer;
            Scene = scene;
        }

        public void CollectShaderRequests(RHIShaderTarget target, IList<ShaderCompileRequest> requests)
        {
            ShaderRequestCount++;
            requests.Add(new ShaderCompileRequest(
                "ThirdPartyFeatureShader", "void main() {}", "main", ShaderStage.Compute));
        }

        public void Dispose() => DisposeCount++;
    }

    private sealed class FeaturePass : IRenderPass
    {
        public string Name => "FeaturePass";
        public RenderPassStage Stage => RenderPassStage.Geometry;
        public void Setup(RenderGraphBuilder builder) { }
        public void Execute(RenderGraphContext context) { }
    }

    private sealed class EmptyServiceProvider : IAibouServiceProvider
    {
        public T GetRequiredService<T>() where T : class => throw new InvalidOperationException();
        public T? GetService<T>() where T : class => null;
        public IReadOnlyList<T> GetServices<T>() where T : class => [];
    }
}
