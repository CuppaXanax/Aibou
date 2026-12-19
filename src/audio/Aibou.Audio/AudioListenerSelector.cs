using System.Numerics;

namespace Aibou.Audio;

/// <summary>
/// Selects and transforms spatial audio listeners.
/// </summary>
public static class AudioListenerSelector
{
    /// <summary>
    /// Maximum number of listeners supported by an audio device.
    /// </summary>
    public const int MaxListeners = 4;

    /// <summary>
    /// Minimum distance advantage, in meters, required for a spatial voice to switch listeners.
    /// </summary>
    public const float ListenerSwitchHysteresisMeters = 0.5f;

    /// <summary>
    /// Selects the nearest listener, preferring the lowest index when distances tie.
    /// </summary>
    /// <exception cref="ArgumentException">The span does not contain between one and four listeners.</exception>
    public static int SelectNearest(ReadOnlySpan<AudioListener> listeners, Vector3 sourcePosition)
    {
        ValidateListenerCount(listeners);

        int nearestIndex = 0;
        float nearestDistanceSquared = Vector3.DistanceSquared(listeners[0].Position, sourcePosition);
        for (int i = 1; i < listeners.Length; i++)
        {
            float distanceSquared = Vector3.DistanceSquared(listeners[i].Position, sourcePosition);
            if (distanceSquared < nearestDistanceSquared)
            {
                nearestIndex = i;
                nearestDistanceSquared = distanceSquared;
            }
        }

        return nearestIndex;
    }

    /// <summary>
    /// Converts a world-space source position into the listener's local coordinate frame.
    /// </summary>
    public static Vector3 ToListenerSpace(in AudioListener listener, Vector3 sourcePosition)
    {
        Quaternion rotation = NormalizeRotation(listener.Rotation);
        return Vector3.Transform(sourcePosition - listener.Position, Quaternion.Conjugate(rotation));
    }

    internal static int SelectWithHysteresis(
        ReadOnlySpan<AudioListener> listeners,
        Vector3 sourcePosition,
        int currentIndex)
    {
        int nearestIndex = SelectNearest(listeners, sourcePosition);
        if ((uint)currentIndex >= (uint)listeners.Length || nearestIndex == currentIndex)
        {
            return nearestIndex;
        }

        float currentDistance = Vector3.Distance(listeners[currentIndex].Position, sourcePosition);
        float nearestDistance = Vector3.Distance(listeners[nearestIndex].Position, sourcePosition);
        if (currentDistance - nearestDistance > ListenerSwitchHysteresisMeters)
        {
            return nearestIndex;
        }

        return currentIndex;
    }

    internal static Quaternion NormalizeRotation(Quaternion rotation)
    {
        return rotation.LengthSquared() > 1e-8f
            ? Quaternion.Normalize(rotation)
            : Quaternion.Identity;
    }

    internal static void ValidateListenerCount(ReadOnlySpan<AudioListener> listeners)
    {
        if (listeners.Length is < 1 or > MaxListeners)
        {
            throw new ArgumentException($"Listener count must be between 1 and {MaxListeners}.", nameof(listeners));
        }
    }
}
