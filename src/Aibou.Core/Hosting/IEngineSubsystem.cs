using Aibou.Core.Memory;

namespace Aibou.Core.Hosting;

/// <summary>
/// Explicit, replaceable, independently testable engine subsystem contract.
/// </summary>
public interface IEngineSubsystem : IDisposable
{
    string Name { get; }
    int ExecutionOrder => 0;
    void Initialize(IAibouServiceProvider services);
    void Tick(FrameContext context);
    void Shutdown();
}
