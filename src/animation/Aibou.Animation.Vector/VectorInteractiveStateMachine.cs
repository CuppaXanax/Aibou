using System.Numerics;
using Aibou.Drawing;

namespace Aibou.Animation.Vector;

/// <summary>Small deterministic state machine for interactive vector scenes.</summary>
public sealed class VectorInteractiveStateMachine
{
    private readonly HashSet<string> _states = new(StringComparer.Ordinal);
    private readonly Dictionary<(string State, string Trigger), string> _transitions = [];

    /// <summary>Creates a machine with one initial symbol state.</summary>
    public VectorInteractiveStateMachine(string initialState)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(initialState);
        _states.Add(initialState);
        CurrentState = initialState;
    }

    /// <summary>The current state/symbol name.</summary>
    public string CurrentState { get; private set; }

    /// <summary>Adds a state before adding transitions to it.</summary>
    public VectorInteractiveStateMachine AddState(string state)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(state);
        if (!_states.Add(state))
        {
            throw new ArgumentException($"Duplicate interactive state '{state}'.", nameof(state));
        }

        return this;
    }

    /// <summary>Adds a unique named trigger transition.</summary>
    public VectorInteractiveStateMachine AddTransition(string from, string trigger, string to)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(from);
        ArgumentException.ThrowIfNullOrWhiteSpace(trigger);
        ArgumentException.ThrowIfNullOrWhiteSpace(to);
        if (!_states.Contains(from) || !_states.Contains(to))
        {
            throw new ArgumentException("Both transition endpoints must already be registered.");
        }

        if (!_transitions.TryAdd((from, trigger), to))
        {
            throw new ArgumentException($"Trigger '{trigger}' is already defined for state '{from}'.", nameof(trigger));
        }

        return this;
    }

    /// <summary>Attempts to fire a trigger and changes state only when a transition is authored.</summary>
    public bool Trigger(string trigger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(trigger);
        if (!_transitions.TryGetValue((CurrentState, trigger), out string? next))
        {
            return false;
        }

        CurrentState = next;
        return true;
    }

    /// <summary>Draws the current symbol state using the supplied movie and frame time.</summary>
    public void Draw(VectorMovie movie, IDrawingCanvas canvas, float timeSeconds, Vector2 cameraOffset = default, VectorRigPose? rig = null)
    {
        ArgumentNullException.ThrowIfNull(movie);
        movie.Draw(CurrentState, canvas, timeSeconds, cameraOffset, rig);
    }
}
