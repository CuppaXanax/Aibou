namespace Aibou.Animation.Blending;

/// <summary>
/// Manages named animation states and timed cross-fade transitions with zero steady-state heap allocations.
/// </summary>
public sealed class AnimationStateMachine
{
    private readonly List<AnimationState> _states = [];
    private readonly Dictionary<string, int> _nameToIndex = new(StringComparer.Ordinal);

    private int _activeStateIndex = -1;
    private int _previousStateIndex = -1;
    private float _activeStateTime;
    private float _previousStateTime;
    private float _transitionElapsed;
    private float _transitionDuration;

    /// <summary>Gets the number of registered states.</summary>
    public int StateCount => _states.Count;

    /// <summary>Gets the zero-based index of the currently active state, or <c>-1</c> if none is active.</summary>
    public int ActiveStateIndex => _activeStateIndex;

    /// <summary>Gets the zero-based index of the previous state being faded out, or <c>-1</c> when not transitioning.</summary>
    public int PreviousStateIndex => _previousStateIndex;

    /// <summary>Gets the elapsed playback time in seconds for the active state.</summary>
    public float ActiveStateTime => _activeStateTime;

    /// <summary>Gets the elapsed playback time in seconds for the previous state during a cross-fade.</summary>
    public float PreviousStateTime => _previousStateTime;

    /// <summary>Gets a value indicating whether a cross-fade transition is currently in progress.</summary>
    public bool IsTransitioning => _previousStateIndex >= 0 && _transitionDuration > 0f;

    /// <summary>Gets the current cross-fade alpha in <c>[0, 1]</c>, where <c>1</c> indicates full active-state weight.</summary>
    public float BlendAlpha => IsTransitioning
        ? System.Math.Clamp(_transitionElapsed / _transitionDuration, 0f, 1f)
        : 1f;

    /// <summary>Registers a new named state in the state machine.</summary>
    /// <param name="name">Unique state name.</param>
    /// <param name="clipIndex">Associated clip or pose index.</param>
    /// <param name="loop">Whether playback loops.</param>
    /// <param name="speed">Playback speed multiplier.</param>
    /// <returns>The created <see cref="AnimationState"/>.</returns>
    public AnimationState AddState(string name, int clipIndex, bool loop = true, float speed = 1f)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (_nameToIndex.ContainsKey(name))
        {
            throw new ArgumentException($"Animation state '{name}' is already registered.", nameof(name));
        }

        int index = _states.Count;
        var state = new AnimationState(name, index, clipIndex, loop, speed);
        _states.Add(state);
        _nameToIndex[name] = index;

        if (_activeStateIndex < 0)
        {
            _activeStateIndex = index;
        }

        return state;
    }

    /// <summary>Gets the registered state at <paramref name="stateIndex"/>.</summary>
    /// <param name="stateIndex">Zero-based state index.</param>
    /// <returns>The corresponding <see cref="AnimationState"/>.</returns>
    public AnimationState GetState(int stateIndex) => _states[stateIndex];

    /// <summary>Immediately activates <paramref name="stateName"/> without blending.</summary>
    /// <param name="stateName">Name of the state to activate.</param>
    public void SetState(string stateName)
    {
        if (!_nameToIndex.TryGetValue(stateName, out int targetIndex))
        {
            throw new KeyNotFoundException($"Animation state '{stateName}' was not found.");
        }

        _activeStateIndex = targetIndex;
        _previousStateIndex = -1;
        _activeStateTime = 0f;
        _previousStateTime = 0f;
        _transitionElapsed = 0f;
        _transitionDuration = 0f;
    }

    /// <summary>Starts a cross-fade transition to <paramref name="stateName"/> over <paramref name="durationSeconds"/>.</summary>
    /// <param name="stateName">Target state name.</param>
    /// <param name="durationSeconds">Cross-fade duration in seconds; values <c>&lt;= 0</c> switch immediately.</param>
    public void CrossFadeTo(string stateName, float durationSeconds)
    {
        if (!_nameToIndex.TryGetValue(stateName, out int targetIndex))
        {
            throw new KeyNotFoundException($"Animation state '{stateName}' was not found.");
        }

        if (_activeStateIndex < 0 || durationSeconds <= 0f || targetIndex == _activeStateIndex)
        {
            _activeStateIndex = targetIndex;
            _previousStateIndex = -1;
            _activeStateTime = 0f;
            _previousStateTime = 0f;
            _transitionElapsed = 0f;
            _transitionDuration = 0f;
            return;
        }

        _previousStateIndex = _activeStateIndex;
        _previousStateTime = _activeStateTime;
        _activeStateIndex = targetIndex;
        _activeStateTime = 0f;
        _transitionElapsed = 0f;
        _transitionDuration = durationSeconds;
    }

    /// <summary>
    /// Advances state timers and any active cross-fade transition by <paramref name="deltaTimeSeconds"/> without heap allocations.
    /// </summary>
    /// <param name="deltaTimeSeconds">Elapsed time step in seconds.</param>
    /// <param name="activeStateIndex">Index of the currently active state, or <c>-1</c> if none.</param>
    /// <param name="previousStateIndex">Index of the fading-out state, or <c>-1</c> when not transitioning.</param>
    /// <param name="blendAlpha">Blend alpha in <c>[0, 1]</c> toward <paramref name="activeStateIndex"/>.</param>
    public void Update(
        float deltaTimeSeconds,
        out int activeStateIndex,
        out int previousStateIndex,
        out float blendAlpha)
    {
        float dt = deltaTimeSeconds > 0f && float.IsFinite(deltaTimeSeconds) ? deltaTimeSeconds : 0f;

        if (_activeStateIndex >= 0)
        {
            _activeStateTime += dt * _states[_activeStateIndex].Speed;
        }

        if (_previousStateIndex >= 0 && _transitionDuration > 0f)
        {
            _previousStateTime += dt * _states[_previousStateIndex].Speed;
            _transitionElapsed += dt;

            if (_transitionElapsed >= _transitionDuration)
            {
                _previousStateIndex = -1;
                _previousStateTime = 0f;
                _transitionElapsed = 0f;
                _transitionDuration = 0f;
            }
        }

        activeStateIndex = _activeStateIndex;
        previousStateIndex = _previousStateIndex;
        blendAlpha = BlendAlpha;
    }
}
