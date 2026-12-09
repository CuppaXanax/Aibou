using Aibou.Core.Memory;

namespace Aibou.Core.Hosting;

/// <summary>
/// Defines a replaceable engine subsystem with explicit startup, per-frame tick, and shutdown lifecycle hooks.
/// </summary>
public interface IEngineSubsystem : IDisposable
{
    string Name { get; }
    int ExecutionOrder => 0;
    void Initialize(IAibouServiceProvider services);
    void Tick(FrameContext context);
    void Shutdown();
}
