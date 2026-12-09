namespace Aibou.World;

/// <summary>
/// Declares the component types read and written by an <see cref="IWorldSystem"/> to enable safe parallel dependency analysis.
/// </summary>
public sealed class SystemAccessDescriptor
{
    private readonly HashSet<Type> _reads = [];
    private readonly HashSet<Type> _writes = [];

    public IReadOnlyCollection<Type> Reads => _reads;
    public IReadOnlyCollection<Type> Writes => _writes;

    public SystemAccessDescriptor Read<T>()
    {
        _reads.Add(typeof(T));
        return this;
    }

    public SystemAccessDescriptor Write<T>()
    {
        _writes.Add(typeof(T));
        return this;
    }

    public bool ConflictsWith(SystemAccessDescriptor other)
    {
        foreach (var w in _writes)
        {
            if (other._writes.Contains(w) || other._reads.Contains(w))
                return true;
        }
        foreach (var w in other._writes)
        {
            if (_reads.Contains(w))
                return true;
        }
        return false;
    }
}
