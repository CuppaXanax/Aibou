namespace Aibou.World;

/// <summary>
/// Declares the component types read and written by an <see cref="IWorldSystem"/> to enable safe parallel dependency analysis.
/// </summary>
public sealed class SystemAccessDescriptor
{
    private readonly HashSet<Type> _reads = [];
    private readonly HashSet<Type> _writes = [];
    private bool _frozen;

    /// <summary>Gets the reads.</summary>
    public IReadOnlyCollection<Type> Reads => _readView ??= Array.AsReadOnly(_reads.ToArray());
    /// <summary>Gets the writes.</summary>
    public IReadOnlyCollection<Type> Writes => _writeView ??= Array.AsReadOnly(_writes.ToArray());

    private IReadOnlyCollection<Type>? _readView;
    private IReadOnlyCollection<Type>? _writeView;

    /// <summary>Declares that this system reads components of type <typeparamref name="T"/>.</summary>
    public SystemAccessDescriptor Read<T>()
    {
        EnsureMutable();
        _reads.Add(typeof(T));
        _readView = null;
        return this;
    }

    /// <summary>Declares that this system writes components of type <typeparamref name="T"/>.</summary>
    public SystemAccessDescriptor Write<T>()
    {
        EnsureMutable();
        _writes.Add(typeof(T));
        _writeView = null;
        return this;
    }

    internal void Freeze() => _frozen = true;

    internal bool AllowsRead(Type component) => _reads.Contains(component) || _writes.Contains(component);

    internal bool AllowsWrite(Type component) => _writes.Contains(component);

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

    private void EnsureMutable()
    {
        if (_frozen)
        {
            throw new InvalidOperationException("A system access descriptor cannot be changed after its system is registered.");
        }
    }
}
