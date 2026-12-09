namespace Aibou.Runtime;

/// <summary>
/// Tracks and broadcasts <see cref="AppLifecycleState"/> transitions for the host application.
/// </summary>
public sealed class AppLifecycle : IAppLifecycle
{
    private AppLifecycleState _state = AppLifecycleState.Running;

    public AppLifecycleState State => _state;
    public event Action<AppLifecycleState, AppLifecycleState>? StateChanged;

    public void TransitionTo(AppLifecycleState newState)
    {
        if (_state == newState) return;
        var previous = _state;
        _state = newState;
        StateChanged?.Invoke(previous, newState);
    }
}
