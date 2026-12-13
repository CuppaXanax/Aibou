namespace Aibou.Runtime;

/// <summary>
/// Tracks and broadcasts <see cref="AppLifecycleState"/> transitions for the host application.
/// </summary>
public sealed class AppLifecycle : IAppLifecycle
{
    private AppLifecycleState _state = AppLifecycleState.Running;

    /// <summary>Gets the state.</summary>
    public AppLifecycleState State => _state;
    /// <summary>Occurs when state changed is raised.</summary>
    public event Action<AppLifecycleState, AppLifecycleState>? StateChanged;

    /// <summary>Performs the transition to operation.</summary>
    public void TransitionTo(AppLifecycleState newState)
    {
        if (_state == newState) return;
        var previous = _state;
        _state = newState;
        StateChanged?.Invoke(previous, newState);
    }
}
