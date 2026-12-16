using Aibou.Animation;
using Aibou.Content;
using Aibou.Core.Hosting;
using Aibou.Rendering;

namespace Aibou.Benchmarks.Core;

/// <summary>
/// DI-hosted <see cref="IBenchmarkScenario"/> wrapping any <see cref="StressScene"/> so the exact same
/// workload runs identically on standalone CLI hosts, desktop apps, and WebGPU/WASM hosts.
/// </summary>
public sealed class StressSceneBenchmarkScenario : IBenchmarkScenario
{
    private readonly string _sceneName;
    private StressScene? _scene;

    public StressSceneBenchmarkScenario(string sceneName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sceneName);
        _sceneName = sceneName;
    }

    public string Id => _sceneName;
    public string DisplayName => $"Scene Stress: {_sceneName}";
    public StressScene? ActiveScene => _scene;

    public void ConfigureHost(AibouHostBuilder builder, uint width, uint height)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder
            .AddContentSystem()
            .AddAnimationSystem()
            .AddStandard3DRenderer(o => StressScene.ConfigureRenderer(o, _sceneName, width, height));
    }

    public void Initialize(IAibouServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var renderer = services.GetRequiredService<RendererSubsystem>();
        var content = services.GetRequiredService<ContentManager>();
        var animation = services.GetRequiredService<IAnimationSystem>();
        _scene = new StressScene(_sceneName, renderer.Scene, content, animation);
    }

    public void Update(double dtSeconds) => _scene?.Update(dtSeconds);

    public void Dispose()
    {
        _scene?.Dispose();
        _scene = null;
    }
}
