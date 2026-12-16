namespace Aibou.Animation.Vector;

/// <summary>How a nested symbol derives its local playhead from the parent.</summary>
public enum VectorNestedPlaybackMode
{
    /// <summary>Use the shared absolute timeline with the instance's speed and offset.</summary>
    Independent,
    /// <summary>Map the parent's normalized duration onto the child's duration.</summary>
    Synchronized
}
