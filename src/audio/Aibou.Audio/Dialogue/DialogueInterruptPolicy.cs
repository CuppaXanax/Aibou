namespace Aibou.Audio.Dialogue;

/// <summary>
/// Specifies how an incoming <see cref="DialogueCue"/> interacts with currently playing dialogue.
/// </summary>
public enum DialogueInterruptPolicy
{
    /// <summary>
    /// Enqueues the incoming cue to play after the active dialogue finishes.
    /// </summary>
    Queue = 0,

    /// <summary>
    /// Interrupts the active cue immediately if the incoming cue has strictly higher priority; otherwise enqueues it.
    /// </summary>
    InterruptLowerPriority = 1,

    /// <summary>
    /// Immediately interrupts any active dialogue and plays the incoming cue.
    /// </summary>
    InterruptAll = 2,
}
