using Aibou.Core.Hosting;

namespace Aibou.Platform;

/// <summary>
/// Defines a platform host subsystem providing window lifecycle management and per-frame input polling.
/// </summary>
public interface IPlatformSubsystem : IEngineSubsystem
{
    /// <summary>Provides the platform window used to manage the host window and its lifecycle.</summary>
    IWindow Window { get; }
    /// <summary>Provides the current platform input state.</summary>
    IInputState Input { get; }
    /// <summary>Provides accessibility preferences reported by the platform.</summary>
    IAccessibilitySettings AccessibilitySettings { get; }
    /// <summary>Provides asynchronous text clipboard access.</summary>
    IClipboard Clipboard { get; }
    /// <summary>Provides the optional native accessibility transport exposed by this platform.</summary>
    IPlatformAccessibilityTransport? AccessibilityTransport => null;
}
