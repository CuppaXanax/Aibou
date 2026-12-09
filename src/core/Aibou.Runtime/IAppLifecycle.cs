namespace Aibou.Runtime;

/// <summary>
/// Exposes application lifecycle state transitions so game systems can pause audio, flush saves, or throttle GPU work during constrained or suspended states.
/// </summary>
public interface IAppLifecycle
{
    AppLifecycleState State { get; }
    event Action<AppLifecycleState, AppLifecycleState>? StateChanged;
    void TransitionTo(AppLifecycleState newState);
}
