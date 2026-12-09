namespace Aibou.Runtime;

/// <summary>
/// Represents the OS-level execution state of the running game application.
/// </summary>
public enum AppLifecycleState : byte
{
    Running = 0,
    Constrained = 1,
    Suspended = 2,
    Terminating = 3
}
