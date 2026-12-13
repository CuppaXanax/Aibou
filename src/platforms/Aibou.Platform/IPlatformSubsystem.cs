using Aibou.Core.Hosting;

namespace Aibou.Platform;

/// <summary>
/// Defines a platform host subsystem providing window lifecycle management and per-frame input polling.
/// </summary>
public interface IPlatformSubsystem : IEngineSubsystem
{
    /// <summary>Gets the window.</summary>
    IWindow Window { get; }
    /// <summary>Gets the input.</summary>
    IInputState Input { get; }
}
