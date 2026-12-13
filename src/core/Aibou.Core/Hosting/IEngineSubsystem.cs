using Aibou.Core.Memory;

namespace Aibou.Core.Hosting;

/// <summary>
/// Defines a replaceable engine subsystem with explicit startup, per-frame tick, and shutdown lifecycle hooks.
/// </summary>
public interface IEngineSubsystem : IDisposable
{
    /// <summary>Gets the name.</summary>
    string Name { get; }
    /// <summary>Gets the execution order.</summary>
    int ExecutionOrder => 0;
    /// <summary>Performs the initialize operation.</summary>
    void Initialize(IAibouServiceProvider services);
    /// <summary>Performs the tick operation.</summary>
    void Tick(FrameContext context);
    /// <summary>Performs the shutdown operation.</summary>
    void Shutdown();
}
