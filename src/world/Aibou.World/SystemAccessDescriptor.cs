namespace Aibou.World;

/// <summary>
/// Declares the component types read and written by an <see cref="IWorldSystem"/> to enable safe parallel dependency analysis.
/// </summary>
public sealed class SystemAccessDescriptor
{
    private readonly HashSet<Type> _reads = [];
    private readonly HashSet<Type> _writes = [];

    /// <summary>Gets the reads.</summary>
    public IReadOnlyCollection<Type> Reads => _reads;
    /// <summary>Gets the writes.</summary>
    public IReadOnlyCollection<Type> Writes => _writes;

    /// <summary>Declares that this system reads components of type <typeparamref name="T"/>.</summary>
    public SystemAccessDescriptor Read<T>()
    {
        _reads.Add(typeof(T));
        return this;
    }

    /// <summary>Declares that this system writes components of type <typeparamref name="T"/>.</summary>
    public SystemAccessDescriptor Write<T>()
    {
        _writes.Add(typeof(T));
        return this;
    }

    /// <summary>Reports whether the declared read/write access sets conflict with another system.</summary>
    public bool ConflictsWith(SystemAccessDescriptor other)
    {
        foreach (var w in _writes)
        {
            if (other._writes.Contains(w) || other._reads.Contains(w))
            {
                return true;
            }
        }
        foreach (var w in other._writes)
        {
            if (_reads.Contains(w))
            {
                return true;
            }
        }
        return false;
    }
}
