using Aibou.Core.Memory;

namespace Aibou.Core.Hosting;

/// <summary>
/// Defines a replaceable engine subsystem with explicit startup, per-frame tick, and shutdown lifecycle hooks.
/// </summary>
public interface IEngineSubsystem : IDisposable
{
    /// <summary>Gets the stable identifier used to register and diagnose this subsystem.</summary>
    string Name { get; }
    /// <summary>Gets the execution order.</summary>
    int ExecutionOrder => 0;
    /// <summary>Initializes this subsystem with the host services before its first tick.</summary>
    void Initialize(IAibouServiceProvider services);
    /// <summary>Advances this subsystem for the current frame.</summary>
    void Tick(FrameContext context);
    /// <summary>Releases subsystem resources after the host stops ticking it.</summary>
    void Shutdown();
}
