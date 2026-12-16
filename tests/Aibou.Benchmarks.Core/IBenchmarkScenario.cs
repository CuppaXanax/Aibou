using Aibou.Core.Hosting;

namespace Aibou.Benchmarks.Core;

/// <summary>
/// Platform- and backend-agnostic benchmark scenario contract that can be hosted identically by
/// standalone CLI runners, desktop showcase apps, and browser WebAssembly hosts via DI.
/// </summary>
public interface IBenchmarkScenario : IDisposable
{
    /// <summary>Gets the stable CLI / selector identifier for this scenario.</summary>
    string Id { get; }

    /// <summary>Gets the human-readable title for this scenario.</summary>
    string DisplayName { get; }

    /// <summary>Configures scenario-specific services and renderer options on the host builder.</summary>
    void ConfigureHost(AibouHostBuilder builder, uint width, uint height);

    /// <summary>Initializes scenario state from the host's DI service provider after startup.</summary>
    void Initialize(IAibouServiceProvider services);

    /// <summary>Advances the scenario by <paramref name="dtSeconds"/>.</summary>
    void Update(double dtSeconds);
}
