namespace Aibou.Core.Jobs;

/// <summary>Identifies a node in a <see cref="JobGraphBuilder"/>.</summary>
public readonly record struct JobNodeHandle
{
    internal JobNodeHandle(object builderIdentity, int index)
    {
        BuilderIdentity = builderIdentity;
        Index = index;
    }

    internal object? BuilderIdentity { get; }
    internal int Index { get; }

    /// <summary>Gets whether this handle identifies a graph node.</summary>
    public bool IsValid => BuilderIdentity is not null && Index >= 0;
}
