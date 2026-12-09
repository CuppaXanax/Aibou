using Aibou.Core.Hosting;

namespace Aibou.Platform;

/// <summary>
/// Defines a platform host subsystem providing window lifecycle management and per-frame input polling.
/// </summary>
public interface IPlatformSubsystem : IEngineSubsystem
{
    IWindow Window { get; }
    IInputState Input { get; }
}
