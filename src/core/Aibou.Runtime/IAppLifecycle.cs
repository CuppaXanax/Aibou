namespace Aibou.Runtime;

/// <summary>
/// Exposes application lifecycle state transitions so game systems can pause audio, flush saves, or throttle GPU work during constrained or suspended states.
/// </summary>
public interface IAppLifecycle
{
    /// <summary>Gets the current application lifecycle state.</summary>
    AppLifecycleState State { get; }
    /// <summary>Occurs when state changed is raised.</summary>
    event Action<AppLifecycleState, AppLifecycleState>? StateChanged;
    /// <summary>Transitions the resource to the requested state.</summary>
    void TransitionTo(AppLifecycleState newState);
}
