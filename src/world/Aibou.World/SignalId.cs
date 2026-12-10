namespace Aibou.World;

/// <summary>
/// Represents a 32-bit hashed identifier for a gameplay signal or connection endpoint.
/// </summary>
public readonly record struct SignalId(uint Value)
{
    /// <summary>
    /// Computes a deterministic 32-bit FNV-1a <see cref="SignalId"/> from a signal name. Intended for load-time initialization.
    /// </summary>
    public static SignalId From(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        uint hash = 2166136261u;
        for (int i = 0; i < name.Length; i++)
        {
            hash ^= name[i];
            hash *= 16777619u;
        }
        return new SignalId(hash);
    }
}
