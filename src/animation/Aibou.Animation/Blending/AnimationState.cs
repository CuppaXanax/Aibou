namespace Aibou.Animation.Blending;

/// <summary>
/// Describes a named animation state registered in an <see cref="AnimationStateMachine"/>.
/// </summary>
public sealed class AnimationState
{
    /// <summary>Gets the unique name of this state.</summary>
    public string Name { get; }

    /// <summary>Gets the zero-based index of this state within its owning state machine.</summary>
    public int StateIndex { get; }

    /// <summary>Gets the clip or pose index associated with this state.</summary>
    public int ClipIndex { get; }

    /// <summary>Gets a value indicating whether playback loops when reaching the end of the clip.</summary>
    public bool Loop { get; }

    /// <summary>Gets or sets the playback speed multiplier.</summary>
    public float Speed { get; set; }

    /// <summary>Initializes a new instance of <see cref="AnimationState"/>.</summary>
    /// <param name="name">Unique state name.</param>
    /// <param name="stateIndex">Zero-based state index.</param>
    /// <param name="clipIndex">Associated clip or pose index.</param>
    /// <param name="loop">Whether playback loops.</param>
    /// <param name="speed">Playback speed multiplier.</param>
    public AnimationState(string name, int stateIndex, int clipIndex, bool loop = true, float speed = 1f)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        Name = name;
        StateIndex = stateIndex;
        ClipIndex = clipIndex;
        Loop = loop;
        Speed = speed;
    }
}
