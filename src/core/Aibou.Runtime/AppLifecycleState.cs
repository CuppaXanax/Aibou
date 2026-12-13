namespace Aibou.Runtime;

/// <summary>
/// Represents the OS-level execution state of the running game application.
/// </summary>
public enum AppLifecycleState : byte
{
    /// <summary>The running option.</summary>
    Running = 0,
    /// <summary>The constrained option.</summary>
    Constrained = 1,
    /// <summary>The suspended option.</summary>
    Suspended = 2,
    /// <summary>The terminating option.</summary>
    Terminating = 3
}
